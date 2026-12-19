// Looplet bridge for the application's own tdl session.
package main

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync/atomic"
	"time"

	"github.com/gotd/td/telegram"
	"github.com/gotd/td/telegram/downloader"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
	"github.com/iyear/tdl/core/dcpool"
	"github.com/iyear/tdl/extension"
	"go.uber.org/zap"

	"looplet.local/tdl-looplet/export"
)

func main() {
	opts := extension.Options{Logger: zap.NewNop()}
	switch {
	case len(os.Args) == 3 && os.Args[1] == "publish" && filepath.IsAbs(os.Args[2]):
		// Never retry a publication on an ambiguous transport failure.
		opts.Middlewares = []telegram.Middleware{}
	case len(os.Args) == 1, len(os.Args) == 2 && (os.Args[1] == "dialogs" || os.Args[1] == "--logout" || filepath.IsAbs(os.Args[1])):
	default:
		fmt.Fprintln(os.Stderr, "Неверная команда расширения.")
		os.Exit(2)
	}
	extension.New(opts)(run)
}

func downloadOriginal(ctx context.Context, dl *downloader.Downloader, rpc downloader.Client, doc *tg.Document, w io.Writer) error {
	_, err := dl.Download(rpc, doc.AsInputDocumentFileLocation()).Stream(ctx, w)
	return err
}

// Keep RPC payloads, account details and local paths out of diagnostics.
func failureKind(err error) string {
	if errors.Is(err, context.DeadlineExceeded) {
		return "timeout"
	}
	if rpc, ok := tgerr.As(err); ok {
		switch rpc.Type {
		case "DC_ID_INVALID", "FILE_MIGRATE", "FILE_REFERENCE_EXPIRED", "FLOOD_WAIT", "AUTH_KEY_UNREGISTERED", "SESSION_REVOKED", "SESSION_EXPIRED":
			return rpc.Type
		}
		return "rpc"
	}
	var network net.Error
	if errors.As(err, &network) {
		return "network"
	}
	return "other"
}

func run(ctx context.Context, e *extension.Extension) error {
	if e.Config().Namespace != "looplet" {
		return errors.New("требуется профиль looplet")
	}
	client := e.Client()
	if len(os.Args) == 2 && os.Args[1] == "dialogs" {
		return listTargets(ctx, client)
	}
	if len(os.Args) == 3 && os.Args[1] == "publish" {
		return publish(ctx, client, os.Args[2])
	}
	if len(os.Args) == 2 && os.Args[1] == "--logout" {
		if _, err := client.API().AuthLogOut(ctx); err != nil {
			return errors.New("не удалось завершить сеанс")
		}
		fmt.Println("LOOPLET logout")
		return nil
	}
	fmt.Println("LOOPLET list_start")
	result, err := client.API().MessagesGetSavedGifs(ctx, 0)
	if err != nil {
		fmt.Println("LOOPLET list_failed", failureKind(err))
		return errors.New("не удалось получить сохранённые GIF")
	}
	saved, ok := result.(*tg.MessagesSavedGifs)
	if !ok {
		return errors.New("Telegram не вернул список GIF")
	}
	fmt.Println("LOOPLET saved", len(saved.Gifs))
	if len(os.Args) == 1 {
		return nil
	}
	dir := os.Args[1]
	if err := os.MkdirAll(dir, 0700); err != nil {
		return errors.New("не удалось создать папку для GIF")
	}
	known := map[string]bool{}
	if os.Getenv("LOOPLET_IMPORT") == "1" {
		data, err := os.ReadFile(filepath.Join(dir, "known"))
		if err != nil {
			return errors.New("не удалось прочитать список загруженных GIF")
		}
		for _, id := range strings.Fields(string(data)) {
			known[id] = true
		}
	}
	var docs []*tg.Document
	var added, skipped, failed atomic.Int32
	for _, item := range saved.Gifs {
		doc, ok := item.(*tg.Document)
		if !ok {
			failed.Add(1)
			continue
		}
		id := strconv.FormatInt(doc.ID, 10)
		if known[id] {
			skipped.Add(1)
			continue
		}
		known[id] = true
		docs = append(docs, doc)
	}
	limit := 1
	if len(docs) > 0 {
		configCtx, cancel := context.WithTimeout(ctx, 10*time.Second)
		cfg, err := client.API().HelpGetAppConfig(configCtx, 0)
		cancel()
		if err == nil {
			small, large := serverLimits(cfg)
			fmt.Printf("LOOPLET limits %d %d\n", small, large)
			limit = parallelism(cfg)
		} else {
			fmt.Println("LOOPLET limits 0 0")
		}
	}
	fmt.Printf("LOOPLET queue %d %d\n", limit, skipped.Load())
	gate := new(cooldown)
	pools := dcpool.NewPool(client, 1, gate)
	defer pools.Close()
	err = runQueue(ctx, docs, limit, func(doc *tg.Document) {
		if gate.wait(ctx) != nil {
			return
		}
		stage := "file"
		written, err := export.Save(ctx, dir, doc.ID, doc.MimeType, doc.Size, func(w io.Writer) error {
			rpc := pools.Client(ctx, doc.DCID)
			stage = "stream"
			err := downloadOriginal(ctx, downloader.NewDownloader(), rpc, doc, w)
			if err == nil {
				stage = "file"
			}
			return err
		})
		switch {
		case err != nil:
			failed.Add(1)
			fmt.Printf("LOOPLET %s_failed %s\n", stage, failureKind(err))
		case written:
			added.Add(1)
			ext := "mp4"
			if doc.MimeType == "image/gif" {
				ext = "gif"
			}
			fmt.Printf("LOOPLET ready tg-%d.%s\n", doc.ID, ext)
		default:
			skipped.Add(1)
		}
	})
	if err != nil {
		return err
	}
	fmt.Printf("LOOPLET result %d %d %d\n", added.Load(), skipped.Load(), failed.Load())
	if failed.Load() != 0 {
		return errors.New("часть GIF не удалось сохранить")
	}
	return nil
}
