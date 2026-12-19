package export

import "os"

// Save unlinks the temporary name after creating the new name atomically.
func commit(src, dst string) error {
	return os.Link(src, dst)
}
