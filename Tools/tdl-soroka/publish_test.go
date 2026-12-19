package main

import (
	"context"
	"encoding/json"
	"os"
	"path/filepath"
	"testing"

	"github.com/gotd/td/bin"
	"github.com/gotd/td/telegram"
	"github.com/gotd/td/telegram/message/peer"
	"github.com/gotd/td/telegram/query/dialogs"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
)

func TestPublishTarget(t *testing.T) {
	c := &tg.Channel{ID: 56, Title: "Канал", Broadcast: true}
	d := dialogs.Elem{Peer: &tg.InputPeerChannel{ChannelID: 56}, Entities: peer.NewEntities(nil, nil, map[int64]*tg.Channel{56: c})}
	if _, ok := describePeer(d); ok {
		t.Fatal("read-only channel")
	}
	c.AdminRights.PostMessages = true
	if got, ok := describePeer(d); !ok || got.ID != -1000000000056 || got.Title != c.Title {
		t.Fatal("channel ID or rights")
	}
	c.Left = true
	if _, ok := describePeer(d); ok {
		t.Fatal("left channel")
	}
}

func TestSendAnimation(t *testing.T) {
	dir := t.TempDir()
	video := filepath.Join(dir, "video.mp4")
	if err := os.WriteFile(video, []byte("sample"), 0600); err != nil {
		t.Fatal(err)
	}
	input := map[string]any{"Path": video, "Caption": "😺 #Кот", "Tags": []map[string]int{{"Offset": 3, "Length": 4}}, "Width": 200, "Height": 142, "Duration": 1.5}
	data, _ := json.Marshal(input)
	if err := os.WriteFile(filepath.Join(dir, "next.json"), data, 0600); err != nil {
		t.Fatal(err)
	}
	var item publication
	if err := command(t.Context(), dir, &item); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(filepath.Join(dir, "next.json")); !os.IsNotExist(err) {
		t.Fatal("command may be replayed")
	}
	dest := &tg.InputPeerChannel{ChannelID: 45}
	for _, expected := range []string{"sent 104", "unknown", "forbidden", "wait 17", "upload_failed"} {
		sends := 0
		api := tg.NewClient(telegram.InvokeFunc(func(ctx context.Context, in bin.Encoder, out bin.Decoder) error {
			switch req := in.(type) {
			case *tg.UploadSaveFilePartRequest:
				if expected == "upload_failed" {
					return context.DeadlineExceeded
				}
				out.(*tg.BoolBox).Bool = &tg.BoolTrue{}
			case *tg.MessagesSendMediaRequest:
				sends++
				if req.Peer != dest || req.RandomID == 0 || req.Message != item.Caption || len(req.Entities) != 1 {
					t.Fatal("bad target or caption")
				}
				tag := req.Entities[0].(*tg.MessageEntityHashtag)
				if tag.Offset != 3 || tag.Length != 4 {
					t.Fatal("bad hashtag")
				}
				media := req.Media.(*tg.InputMediaUploadedDocument)
				if media.NosoundVideo || media.ForceFile || media.MimeType != "video/mp4" {
					t.Fatal("not animation")
				}
				if _, ok := media.Attributes[0].(*tg.DocumentAttributeAnimated); !ok {
					t.Fatal("missing animated attribute")
				}
				v := media.Attributes[1].(*tg.DocumentAttributeVideo)
				if v.W != 200 || v.H != 142 || v.Duration != 1.5 || !v.Nosound {
					t.Fatal("bad video metadata")
				}
				switch expected {
				case "forbidden":
					return tgerr.New(403, "CHAT_WRITE_FORBIDDEN")
				case "wait 17":
					return tgerr.New(420, "FLOOD_WAIT_17")
				case "unknown":
					return context.DeadlineExceeded
				}
				out.(*tg.UpdatesBox).Updates = &tg.Updates{Updates: []tg.UpdateClass{&tg.UpdateMessageID{RandomID: req.RandomID + 1, ID: 77}, &tg.UpdateMessageID{RandomID: req.RandomID, ID: 104}}}
			default:
				t.Fatalf("unexpected call %T", req)
			}
			return nil
		}))
		if got := sendOne(t.Context(), api, dest, item); got != expected || sends > 1 || (expected == "upload_failed" && sends != 0) {
			t.Fatalf("got %s for %s (%d calls)", got, expected, sends)
		}
	}
	if confirmed(&tg.UpdatesCombined{Updates: []tg.UpdateClass{&tg.UpdateMessageID{ID: 3, RandomID: 7}}}, 8) != 0 {
		t.Fatal("unrelated update accepted")
	}
	if confirmed(&tg.UpdateShortSentMessage{ID: 6}, 8) != 6 {
		t.Fatal("short acknowledgement")
	}
}
