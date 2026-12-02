package main

import (
	"errors"
	"io"
	"io/fs"
	"os"
	"path"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"time"
)

const maxUpload = 64 << 20 // 64 MiB per file

// FileEntry matches what the app's explorer reads.
type FileEntry struct {
	Name       string `json:"name"`
	IsFile     bool   `json:"isFile"`
	Size       int64  `json:"size"`
	ModifyTime int64  `json:"modifyTime"`
	Extension  string `json:"extension,omitempty"`
}

// cleanRel validates a slash path relative to the bot folder ("" is the folder itself).
func cleanRel(p string) (string, error) {
	p = strings.Trim(p, "/")
	if p == "" {
		return "", nil
	}
	if strings.ContainsAny(p, "\\\x00") {
		return "", errors.New("invalid path")
	}
	for _, seg := range strings.Split(p, "/") {
		if seg == "" || seg == "." || seg == ".." || len(seg) > 255 {
			return "", errors.New("invalid path")
		}
		for _, r := range seg {
			if r < 32 || r == 127 {
				return "", errors.New("invalid path")
			}
		}
	}
	return p, nil
}

// BotFiles gives confined access to one bot folder: os.Root refuses "..", absolute paths and
// symbolic links that lead outside, even if the bot created them.
type BotFiles struct {
	root     *os.Root
	uid, gid int
}

func OpenBotFiles(dir string, uid, gid int) (*BotFiles, error) {
	r, err := os.OpenRoot(dir)
	if err != nil {
		return nil, err
	}
	return &BotFiles{root: r, uid: uid, gid: gid}, nil
}

func (f *BotFiles) Close() error { return f.root.Close() }

func osPath(rel string) string {
	if rel == "" {
		return "."
	}
	return filepath.FromSlash(rel)
}

func (f *BotFiles) Stat(rel string) (fs.FileInfo, error) { return f.root.Stat(osPath(rel)) }

func (f *BotFiles) List(rel string) ([]FileEntry, error) {
	d, err := f.root.Open(osPath(rel))
	if err != nil {
		return nil, err
	}
	defer d.Close()
	entries, err := d.ReadDir(5000)
	if err != nil && !errors.Is(err, io.EOF) {
		return nil, err
	}
	list := make([]FileEntry, 0, len(entries))
	for _, e := range entries {
		info, err := e.Info()
		if err != nil {
			continue
		}
		item := FileEntry{Name: e.Name(), IsFile: !info.IsDir(), ModifyTime: info.ModTime().Unix()}
		if item.IsFile {
			item.Size = info.Size()
			item.Extension = strings.TrimPrefix(path.Ext(e.Name()), ".")
		}
		list = append(list, item)
	}
	sort.Slice(list, func(i, j int) bool { return list[i].Name < list[j].Name })
	return list, nil
}

func (f *BotFiles) Open(rel string) (*os.File, error) { return f.root.Open(osPath(rel)) }

// Mkdir creates a folder (and its parents) owned by the bot.
func (f *BotFiles) Mkdir(rel string) error {
	if rel == "" {
		return nil
	}
	parts := strings.Split(rel, "/")
	for i := range parts {
		p := osPath(strings.Join(parts[:i+1], "/"))
		err := f.root.Mkdir(p, 0o750)
		if errors.Is(err, fs.ErrExist) {
			if info, serr := f.root.Stat(p); serr == nil && info.IsDir() {
				continue
			}
			return errors.New("a file already uses this name")
		}
		if err != nil {
			return err
		}
		f.chown(p)
	}
	return nil
}

// Write replaces a file atomically (temporary file, then rename) and gives it to the bot user.
func (f *BotFiles) Write(rel string, body io.Reader) (int64, error) {
	if rel == "" {
		return 0, errors.New("cannot write the bot folder itself")
	}
	if parent := path.Dir(rel); parent != "." {
		if err := f.Mkdir(parent); err != nil {
			return 0, err
		}
	}
	if info, err := f.root.Lstat(osPath(rel)); err == nil && info.IsDir() {
		return 0, errors.New("a folder already uses this name")
	}
	suffix, err := randomHex(6)
	if err != nil {
		return 0, err
	}
	tmp := osPath(path.Join(path.Dir(rel), ".disdock-upload-"+suffix))
	out, err := f.root.OpenFile(tmp, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0o640)
	if err != nil {
		return 0, err
	}
	n, err := io.Copy(out, io.LimitReader(body, maxUpload+1))
	if err == nil && n > maxUpload {
		err = errors.New("file larger than 64 MiB")
	}
	if err == nil {
		err = out.Sync()
	}
	if cerr := out.Close(); err == nil {
		err = cerr
	}
	if err == nil {
		f.chown(tmp)
		err = f.root.Rename(tmp, osPath(rel))
	}
	if err != nil {
		f.root.Remove(tmp)
		return 0, err
	}
	now := time.Now()
	f.root.Chtimes(osPath(rel), now, now)
	return n, nil
}

func (f *BotFiles) Delete(rel string) error {
	if rel == "" {
		return errors.New("cannot delete the bot folder itself")
	}
	if _, err := f.root.Lstat(osPath(rel)); err != nil {
		return err
	}
	return f.root.RemoveAll(osPath(rel))
}

// Executable keeps the execute bit of deployed scripts and binaries (owner and group only).
func (f *BotFiles) Executable(rel string) error {
	if runtime.GOOS != "linux" {
		return nil
	}
	return f.root.Chmod(osPath(rel), 0o750)
}

func (f *BotFiles) chown(p string) {
	if runtime.GOOS == "linux" && f.uid >= 0 && f.gid >= 0 {
		f.root.Lchown(p, f.uid, f.gid)
	}
}
