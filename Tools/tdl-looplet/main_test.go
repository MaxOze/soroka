package main

import (
	"bytes"
	"context"
	"errors"
	"testing"

	"github.com/gotd/td/telegram/downloader"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
)

type sampleRPC struct {
	downloader.Client
	document *tg.Document
	data     []byte
}

func TestFailureKind(t *testing.T) {
	for err, want := range map[error]string{
		context.DeadlineExceeded:         "timeout",
		tgerr.New(400, "DC_ID_INVALID"):  "DC_ID_INVALID",
		tgerr.New(303, "FILE_MIGRATE_4"): "FILE_MIGRATE",
		tgerr.New(400, "PRIVATE_VALUE"):  "rpc",
		errors.New("private path"):       "other",
	} {
		if got := failureKind(err); got != want {
			t.Errorf("got %q, want %q", got, want)
		}
	}
}

func (s sampleRPC) UploadGetFile(_ context.Context, req *tg.UploadGetFileRequest) (tg.UploadFileClass, error) {
	loc, ok := req.Location.(*tg.InputDocumentFileLocation)
	if !ok || loc.ThumbSize != "" || loc.ID != s.document.ID || loc.AccessHash != s.document.AccessHash ||
		!bytes.Equal(loc.FileReference, s.document.FileReference) {
		return nil, errors.New("wrong document or thumbnail requested")
	}
	start := int(req.Offset)
	end := min(start+req.Limit, len(s.data))
	return &tg.UploadFile{Bytes: s.data[start:end]}, nil
}

func TestDownloadOriginal(t *testing.T) {
	doc := &tg.Document{ID: 42, AccessHash: 17, FileReference: []byte{7, 1, 2}}
	rpc := sampleRPC{document: doc, data: bytes.Repeat([]byte("sample"), 1000)}
	var dst bytes.Buffer
	if err := downloadOriginal(t.Context(), downloader.NewDownloader().WithPartSize(4096), rpc, doc, &dst); err != nil {
		t.Fatal(err)
	}
	if !bytes.Equal(dst.Bytes(), rpc.data) {
		t.Fatal("incomplete download")
	}
}
