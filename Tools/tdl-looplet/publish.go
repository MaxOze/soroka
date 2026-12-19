package main

import (
	"context"
	"crypto/rand"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"time"
	"unicode/utf16"

	"github.com/gotd/td/telegram"
	"github.com/gotd/td/telegram/query/dialogs"
	"github.com/gotd/td/telegram/uploader"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
)

type destination struct {
	ID    int64
	Title string
}

// Use the same signed chat IDs as the existing collection. Never export access hashes.
func describePeer(e dialogs.Elem) (destination, bool) {
	switch p := e.Peer.(type) {
	case *tg.InputPeerChannel:
		c, ok := e.Entities.Channel(p.ChannelID)
		if ok && !c.Left && (!c.Broadcast || c.Creator || c.AdminRights.PostMessages) {
			return destination{-1000000000000 - p.ChannelID, c.Title}, true
		}
	case *tg.InputPeerChat:
		c, ok := e.Entities.Chat(p.ChatID)
		if ok && !c.Left && !c.Deactivated {
			return destination{-p.ChatID, c.Title}, true
		}
	case *tg.InputPeerUser:
		u, ok := e.Entities.User(p.UserID)
		if ok && !u.Deleted {
			name := strings.TrimSpace(u.FirstName + " " + u.LastName)
			if u.Self {
				name = "Избранное"
			}
			if name == "" {
				name = u.Username
			}
			return destination{p.UserID, name}, name != ""
		}
	}
	return destination{}, false
}

// With no folder filter Telegram includes archived dialogs as well.
func targets(ctx context.Context, api *tg.Client, find int64) ([]destination, tg.InputPeerClass, error) {
	ctx, cancel := context.WithTimeout(ctx, 90*time.Second)
	defer cancel()
	list := []destination{}
	seen := map[int64]bool{}
	it := dialogs.NewQueryBuilder(api).GetDialogs().BatchSize(100).Iter()
	for it.Next(ctx) {
		e := it.Value()
		d, ok := describePeer(e)
		if !ok || seen[d.ID] {
			continue
		}
		if d.ID == find {
			return nil, e.Peer, nil
		}
		seen[d.ID] = true
		if find == 0 {
			list = append(list, d)
		}
	}
	return list, nil, it.Err()
}

func listTargets(ctx context.Context, c *telegram.Client) error {
	self, err := c.Self(ctx)
	if err != nil {
		return errors.New("не удалось проверить аккаунт")
	}
	list, _, err := targets(ctx, c.API(), 0)
	if err != nil {
		return errors.New("не удалось получить список чатов")
	}
	data, err := json.Marshal(struct {
		Account int64
		Chats   []destination
	}{self.ID, list})
	if err != nil {
		return err
	}
	fmt.Println("LOOPLET dialogs", string(data))
	return nil
}

type publication struct {
	Path, Caption string
	Width, Height int
	Duration      float64
	Tags          []struct{ Offset, Length int }
}

func (p publication) request(peer tg.InputPeerClass, file tg.InputFileClass, randomID int64) *tg.MessagesSendMediaRequest {
	media := &tg.InputMediaUploadedDocument{File: file, MimeType: "video/mp4", Attributes: []tg.DocumentAttributeClass{
		&tg.DocumentAttributeAnimated{},
		&tg.DocumentAttributeVideo{Nosound: true, SupportsStreaming: true, W: p.Width, H: p.Height, Duration: p.Duration},
		&tg.DocumentAttributeFilename{FileName: "animation.mp4"},
	}}
	req := &tg.MessagesSendMediaRequest{Peer: peer, RandomID: randomID, Message: p.Caption, Media: media}
	for _, t := range p.Tags {
		req.Entities = append(req.Entities, &tg.MessageEntityHashtag{Offset: t.Offset, Length: t.Length})
	}
	return req
}

func confirmed(result tg.UpdatesClass, randomID int64) int {
	var updates []tg.UpdateClass
	switch u := result.(type) {
	case *tg.UpdateShortSentMessage:
		return u.ID
	case *tg.Updates:
		updates = u.Updates
	case *tg.UpdatesCombined:
		updates = u.Updates
	case *tg.UpdateShort:
		updates = []tg.UpdateClass{u.Update}
	}
	for _, raw := range updates {
		if m, ok := raw.(*tg.UpdateMessageID); ok && m.RandomID == randomID {
			return m.ID
		}
	}
	return 0
}

// One private, short-lived directory per process. Each command is atomically
// renamed into place and consumed exactly once, including on cancellation.
func command(ctx context.Context, dir string, body any) error {
	path := filepath.Join(dir, "next.json")
	tick := time.NewTicker(80 * time.Millisecond)
	defer tick.Stop()
	timeout := time.NewTimer(5 * time.Minute)
	defer timeout.Stop()
	for {
		data, err := os.ReadFile(path)
		if err == nil {
			if err = os.Remove(path); err != nil {
				return err
			}
			return json.Unmarshal(data, body)
		}
		if !os.IsNotExist(err) {
			return err
		}
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-timeout.C:
			return context.DeadlineExceeded
		case <-tick.C:
		}
	}
}

func sendOne(ctx context.Context, api *tg.Client, peer tg.InputPeerClass, p publication) string {
	ctx, cancel := context.WithTimeout(ctx, 5*time.Minute)
	defer cancel()
	if !filepath.IsAbs(p.Path) || filepath.Ext(p.Path) != ".mp4" || p.Width <= 0 || p.Height <= 0 || p.Duration <= 0 ||
		strings.TrimSpace(p.Caption) == "" || len(utf16.Encode([]rune(p.Caption))) > 1024 {
		return "invalid"
	}
	var randomID int64
	if binary.Read(rand.Reader, binary.LittleEndian, &randomID) != nil || randomID == 0 {
		return "invalid"
	}
	file, err := uploader.NewUploader(api).WithThreads(1).FromPath(ctx, p.Path)
	if err != nil {
		return "upload_failed"
	}
	result, err := api.MessagesSendMedia(ctx, p.request(peer, file, randomID))
	if err != nil {
		if rpc, ok := tgerr.As(err); ok {
			switch rpc.Type {
			case "CHAT_WRITE_FORBIDDEN", "CHAT_ADMIN_REQUIRED", "CHANNEL_PRIVATE", "CHAT_SEND_GIFS_FORBIDDEN", "CHAT_SEND_MEDIA_FORBIDDEN":
				return "forbidden"
			case "FLOOD_WAIT", "SLOWMODE_WAIT":
				return fmt.Sprintf("wait %d", rpc.Argument)
			case "MEDIA_INVALID", "MESSAGE_TOO_LONG", "ENTITY_BOUNDS_INVALID", "MEDIA_CAPTION_TOO_LONG":
				return "invalid"
			}
		}
		return "unknown"
	}
	if id := confirmed(result, randomID); id > 0 {
		return fmt.Sprintf("sent %d", id)
	}
	return "unknown"
}

func publish(ctx context.Context, c *telegram.Client, dir string) error {
	var target struct{ Account, Chat int64 }
	if command(ctx, dir, &target) != nil || target.Account <= 0 || target.Chat == 0 {
		return errors.New("неверный адресат")
	}
	self, err := c.Self(ctx)
	if err != nil {
		return errors.New("не удалось проверить аккаунт")
	}
	if self.ID != target.Account {
		fmt.Println("LOOPLET account_changed")
		return nil
	}
	_, peer, err := targets(ctx, c.API(), target.Chat)
	if err != nil || peer == nil {
		fmt.Println("LOOPLET unavailable")
		return nil
	}
	fmt.Println("LOOPLET publisher_ready")
	for {
		var item publication
		if err := command(ctx, dir, &item); err != nil {
			return errors.New("публикация прервана")
		}
		if item.Path == "" {
			return nil
		}
		result := sendOne(ctx, c.API(), peer, item)
		fmt.Println("LOOPLET", result)
		if !strings.HasPrefix(result, "sent ") {
			return nil
		}
	}
}
