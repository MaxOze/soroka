// Package export writes complete animations without overwriting existing files.
package export

import (
	"context"
	"errors"
	"io"
	"os"
	"path/filepath"
	"strconv"
)

// Save uses Telegram document IDs for local filenames and import deduplication.
func Save(ctx context.Context, dir string, id int64, mime string, size int64, download func(io.Writer) error) (bool, error) {
	if err := ctx.Err(); err != nil {
		return false, err
	}
	ext := map[string]string{"image/gif": ".gif", "video/mp4": ".mp4"}[mime]
	if ext == "" || size <= 0 || id == 0 {
		return false, errors.New("некорректное описание GIF")
	}
	path := filepath.Join(dir, "tg-"+strconv.FormatInt(id, 10)+ext)
	if info, err := os.Lstat(path); err == nil {
		if info.Mode().IsRegular() && info.Size() == size {
			return false, nil
		}
		return false, errors.New("конфликт с существующим файлом")
	} else if !os.IsNotExist(err) {
		return false, err
	}

	f, err := os.CreateTemp(dir, ".looplet-*.part")
	if err != nil {
		return false, err
	}
	defer os.Remove(f.Name())
	err = download(f)
	closeErr := f.Close()
	if err != nil {
		return false, err
	}
	if closeErr != nil {
		return false, closeErr
	}
	if err := ctx.Err(); err != nil {
		return false, err
	}
	info, err := os.Stat(f.Name())
	if err != nil {
		return false, err
	}
	if info.Size() != size {
		return false, errors.New("размер файла не совпадает с данными Telegram")
	}
	if err := commit(f.Name(), path); err != nil {
		return false, err
	}
	return true, nil
}
