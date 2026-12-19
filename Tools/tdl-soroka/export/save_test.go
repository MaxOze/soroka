package export

import (
	"context"
	"encoding/base64"
	"errors"
	"io"
	"os"
	"path/filepath"
	"testing"
)

func TestSave(t *testing.T) {
	dir := t.TempDir()
	ctx := context.Background()
	gif, err := base64.StdEncoding.DecodeString("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==")
	if err != nil {
		t.Fatal(err)
	}
	calls := 0
	save := func() (bool, error) {
		return Save(ctx, dir, 7, "image/gif", int64(len(gif)), func(w io.Writer) error {
			calls++
			_, err := w.Write(gif)
			return err
		})
	}
	if ok, err := save(); err != nil || !ok {
		t.Fatal(ok, err)
	}
	if ok, err := save(); err != nil || ok || calls != 1 {
		t.Fatal(ok, err, calls)
	}
	data, err := os.ReadFile(filepath.Join(dir, "tg-7.gif"))
	if err != nil || string(data) != string(gif) {
		t.Fatal("wrong file")
	}
}

func TestIncomplete(t *testing.T) {
	for _, mode := range []string{"short", "cancel", "failure", "conflict", "unsupported"} {
		t.Run(mode, func(t *testing.T) {
			dir := t.TempDir()
			ctx, cancel := context.WithCancel(context.Background())
			defer cancel()
			dest := filepath.Join(dir, "tg-9.mp4")
			mime := "video/mp4"
			if mode == "unsupported" {
				mime = "image/jpeg"
			}
			ok, err := Save(ctx, dir, 9, mime, 4, func(w io.Writer) error {
				if mode == "unsupported" {
					t.Fatal("downloaded unsupported type")
				}
				if mode == "short" {
					return nil
				}
				if _, err := io.WriteString(w, "data"); err != nil {
					t.Fatal(err)
				}
				switch mode {
				case "cancel":
					cancel()
				case "failure":
					return errors.New("offline")
				case "conflict":
					if err := os.WriteFile(dest, []byte("original"), 0600); err != nil {
						t.Fatal(err)
					}
				}
				return nil
			})
			if ok || err == nil {
				t.Fatal("accepted invalid download")
			}
			if mode == "conflict" {
				data, err := os.ReadFile(dest)
				if err != nil || string(data) != "original" {
					t.Fatal("existing file changed")
				}
				if err := os.Remove(dest); err != nil {
					t.Fatal(err)
				}
			}
			if entries, err := os.ReadDir(dir); err != nil || len(entries) != 0 {
				t.Fatal("incomplete file left behind")
			}
		})
	}
}
