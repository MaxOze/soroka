package main

import (
	"context"
	"fmt"
	"sync"
	"time"

	"github.com/gotd/td/bin"
	"github.com/gotd/td/telegram"
	"github.com/gotd/td/tg"
	"github.com/gotd/td/tgerr"
)

// One global queue, even across DCs. Large documents run alone.
const largeFile = 20_000_000

func serverLimits(config tg.HelpAppConfigClass) (small, large int) {
	if c, ok := config.(*tg.HelpAppConfig); ok {
		if obj, ok := c.Config.(*tg.JSONObject); ok {
			for _, field := range obj.Value {
				n, ok := field.Value.(*tg.JSONNumber)
				if !ok || n.Value < 1 {
					continue
				}
				switch field.Key {
				case "small_queue_max_active_operations_count":
					small = int(n.Value)
				case "large_queue_max_active_operations_count":
					large = int(n.Value)
				}
			}
		}
	}
	return small, large
}

func parallelism(config tg.HelpAppConfigClass) int {
	small, _ := serverLimits(config)
	return max(1, min(3, small))
}

// All file requests share the longest active server cooldown, including
// requests for the next chunk of an already running download.
type cooldown struct {
	mu    sync.Mutex
	until time.Time
}

func (g *cooldown) wait(ctx context.Context) error {
	for {
		g.mu.Lock()
		delay := time.Until(g.until)
		g.mu.Unlock()
		if delay <= 0 {
			return ctx.Err()
		}
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-time.After(delay):
		}
	}
}

func (g *cooldown) Handle(next tg.Invoker) telegram.InvokeFunc {
	return func(ctx context.Context, in bin.Encoder, out bin.Decoder) error {
		for {
			if err := g.wait(ctx); err != nil {
				return err
			}
			// A server-requested pause consumes no part of the RPC timeout.
			request, cancel := context.WithTimeout(ctx, 2*time.Minute)
			err := next.Invoke(request, in, out)
			cancel()
			delay, ok := tgerr.AsFloodWait(err)
			if !ok {
				return err
			}
			delay = max(time.Second, delay+time.Second)
			deadline := time.Now().Add(delay)
			g.mu.Lock()
			if deadline.After(g.until) {
				g.until = deadline
				fmt.Printf("LOOPLET wait %d\n", int64(delay/time.Second))
			}
			g.mu.Unlock()
		}
	}
}

func runQueue(ctx context.Context, docs []*tg.Document, limit int, process func(*tg.Document)) error {
	var group sync.WaitGroup
	defer group.Wait()
	slots := make(chan struct{}, max(1, min(3, limit)))
	for _, doc := range docs {
		if ctx.Err() != nil {
			return ctx.Err()
		}
		if doc.Size >= largeFile {
			group.Wait()
			if ctx.Err() != nil {
				return ctx.Err()
			}
			process(doc)
			continue
		}
		select {
		case slots <- struct{}{}:
		case <-ctx.Done():
			return ctx.Err()
		}
		group.Add(1)
		go func() {
			defer group.Done()
			defer func() { <-slots }()
			if ctx.Err() == nil {
				process(doc)
			}
		}()
	}
	group.Wait()
	return ctx.Err()
}
