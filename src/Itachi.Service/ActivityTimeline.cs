using Itachi.Core.Security;

namespace Itachi.Service;

public sealed record ActivityPoint(DateTimeOffset At, string App, string Title, DateTimeOffset? Until = null);

/// <summary>RAM only. Close the previous interval even when the next window is private.</summary>
public sealed class ActivityTimeline
{
    const int Capacity = 60;
    readonly Lock _gate = new();
    readonly ActivityPoint?[] _items = new ActivityPoint[Capacity];
    int _next, _count;

    public void Record(DateTimeOffset at, string? app, string? title)
    {
        app = app?.Trim() ?? "";
        title = title?.Trim() ?? "";
        var skip = (app.Length == 0 && title.Length == 0) || SensitiveRedactor.IsSensitiveWindow(app) || SensitiveRedactor.IsSensitiveWindow(title);
        app = SensitiveRedactor.Redact(app);
        title = SensitiveRedactor.Redact(title);
        lock (_gate)
        {
            var prev = (_next + Capacity - 1) % Capacity;
            if (_items[prev] is { Until: null } last)
            {
                if (!skip && last.App == app && last.Title == title) return;
                _items[prev] = last with { Until = at };
            }
            if (skip) return;
            _items[_next] = new(at, app, title);
            _next = (_next + 1) % Capacity;
            _count = Math.Min(_count + 1, Capacity);
        }
    }

    public ActivityPoint[] Query(DateTimeOffset since, DateTimeOffset until)
    {
        lock (_gate)
        {
            List<ActivityPoint> rows = [];
            for (int i = _count; i > 0; i--)
            {
                var item = _items[(_next + Capacity - i) % Capacity]!;
                if (item.At <= until && (item.Until == null || item.Until > since)) rows.Add(item);
            }
            return rows.ToArray();
        }
    }

    public ActivityPoint? At(DateTimeOffset time) => Query(time, time).LastOrDefault();
}
