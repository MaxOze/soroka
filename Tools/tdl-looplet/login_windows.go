package main

import (
	"fmt"
	"io"
	"os"
	"path/filepath"
	"unsafe"

	"golang.org/x/sys/windows"
)

// Keep the CLI's interactive password prompt on a private terminal, even
// though Avalonia starts the bridge with redirected streams and no console.
func loginTerminal(exe string) error {
	input, send, err := os.Pipe()
	if err != nil {
		return err
	}
	defer input.Close()
	defer send.Close()
	read, output, err := os.Pipe()
	if err != nil {
		return err
	}
	defer read.Close()
	defer output.Close()
	var pc windows.Handle
	if err = windows.CreatePseudoConsole(windows.Coord{X: 120, Y: 70}, windows.Handle(input.Fd()), windows.Handle(output.Fd()), 0, &pc); err != nil {
		return err
	}
	defer windows.ClosePseudoConsole(pc)
	attrs, err := windows.NewProcThreadAttributeList(1)
	if err != nil {
		return err
	}
	defer attrs.Delete()
	// This attribute takes a handle by value, not a pointer to Go memory.
	update := windows.NewLazySystemDLL("kernel32.dll").NewProc("UpdateProcThreadAttribute")
	ok, _, updateErr := update.Call(uintptr(unsafe.Pointer(attrs.List())), 0,
		windows.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, uintptr(pc), unsafe.Sizeof(pc), 0, 0)
	if ok == 0 {
		return updateErr
	}
	start := windows.StartupInfoEx{ProcThreadAttributeList: attrs.List()}
	start.Cb = uint32(unsafe.Sizeof(start))
	var proc windows.ProcessInformation
	path, err := windows.UTF16PtrFromString(exe)
	if err != nil {
		return err
	}
	args, err := windows.UTF16PtrFromString(fmt.Sprintf("\"%s\" -n looplet login -T qr", exe))
	if err != nil {
		return err
	}
	// Prevent the child from inheriting Avalonia's redirected pipes instead
	// of the pseudoconsole. Go keeps its own handles to the original pipes.
	for _, std := range []uint32{windows.STD_INPUT_HANDLE, windows.STD_OUTPUT_HANDLE, windows.STD_ERROR_HANDLE} {
		if err = windows.SetStdHandle(std, 0); err != nil {
			return err
		}
	}
	if err = windows.CreateProcess(path, args, nil, nil, false, windows.EXTENDED_STARTUPINFO_PRESENT, nil, nil, &start.StartupInfo, &proc); err != nil {
		return err
	}
	defer windows.CloseHandle(proc.Process)
	windows.CloseHandle(proc.Thread)
	input.Close()
	output.Close()
	go io.Copy(send, os.Stdin)
	go io.Copy(os.Stdout, read)
	if _, err = windows.WaitForSingleObject(proc.Process, windows.INFINITE); err != nil {
		return err
	}
	var code uint32
	if err = windows.GetExitCodeProcess(proc.Process, &code); err != nil {
		return err
	}
	if code != 0 {
		return fmt.Errorf("login failed")
	}
	return nil
}

func init() {
	if len(os.Args) == 2 && os.Args[1] == "--qr-terminal" {
		dir, err := os.Getwd()
		if err != nil || loginTerminal(filepath.Join(dir, "tdl.exe")) != nil {
			os.Exit(1)
		}
		os.Exit(0)
	}
}
