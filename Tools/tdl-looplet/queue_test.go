package main

import (
	"context"
	"sync/atomic"
	"testing"
	"time"

	"github.com/gotd/td/bin"
	"github.com/gotd/td/telegram"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
)

func TestLimit(t *testing.T) {
	if parallelism(nil) != 1 {
		t.Fatal("missing config")
	}
	for n, want := range map[int]int{0: 1, 1: 1, 2: 2, 5: 3, 100: 3} {
		cfg := &tg.HelpAppConfig{Config: &tg.JSONObject{Value: []tg.JSONObjectValue{
			{Key: "small_queue_max_active_operations_count", Value: &tg.JSONNumber{Value: float64(n)}},
			{Key: "large_queue_max_active_operations_count", Value: &tg.JSONNumber{Value: 2}},
		}}}
		if small, large := serverLimits(cfg); small != n || large != 2 {
			t.Fatal("server limits")
		}
		if parallelism(cfg) != want {
			t.Errorf("limit %d", n)
		}
	}
}

func TestFullQueue(t *testing.T) {
	docs := make([]*tg.Document, 10)
	for i := range docs {
		docs[i] = &tg.Document{Size: 100}
	}
	docs[4].Size = largeFile
	var active, finished atomic.Int32
	var large atomic.Bool
	start := make(chan struct{})
	err := runQueue(t.Context(), docs, 3, func(d *tg.Document) {
		a := active.Add(1)
		if a > 3 || large.Load() {
			t.Error("parallelism exceeded")
		}
		if d.Size >= largeFile {
			large.Store(true)
			if a != 1 || finished.Load() != 4 {
				t.Error("large download overlapped")
			}
		}
		if finished.Load() == 0 {
			if a == 3 {
				close(start)
			}
			select {
			case <-start:
			case <-time.After(time.Second):
				t.Error("never reached 3")
			}
		}
		if d.Size >= largeFile {
			large.Store(false)
		}
		finished.Add(1)
		active.Add(-1)
	})
	if err != nil || finished.Load() != 10 {
		t.Fatal("incomplete queue")
	}
}

func TestCooldown(t *testing.T) {
	for _, kind := range []string{"FLOOD_WAIT_3", "FLOOD_PREMIUM_WAIT_3"} {
		gate := new(cooldown)
		ctx, cancel := context.WithCancel(t.Context())
		calls := 0
		next := gate.Handle(telegram.InvokeFunc(func(context.Context, bin.Encoder, bin.Decoder) error {
			calls++
			cancel()
			return tgerr.New(420, kind)
		}))
		if next.Invoke(ctx, nil, nil) != context.Canceled || calls != 1 || time.Until(gate.until) < 3*time.Second {
			t.Fatal(kind)
		}
		other, stop := context.WithTimeout(t.Context(), time.Millisecond*10)
		if next.Invoke(other, nil, nil) != context.DeadlineExceeded || calls != 1 {
			t.Error("other worker bypassed cooldown")
		}
		stop()
	}
}
