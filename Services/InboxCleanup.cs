using System.Collections.Specialized;

namespace TzOrbity;

/// <summary>Expira os avisos locais mesmo com a ilha recolhida e a leitura do Windows desligada.</summary>
internal static class InboxCleanup
{
    static DispatcherTimer? _timer;
    static int _minutes;

    internal static void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background);
        _timer.Tick += Tick;
        Settings.Changed += Configure;
        Configure();
    }

    internal static void Stop()
    {
        Settings.Changed -= Configure;
        Hub.Inbox.CollectionChanged -= OnChange;
        _minutes = 0;
        if (_timer == null) return;
        _timer.Stop();
        _timer.Tick -= Tick;
        _timer = null;
    }

    static void Configure()
    {
        int minutes = Settings.Current.InboxAutoClearMinutes;
        if (_minutes == minutes) return;
        _minutes = minutes;
        Hub.Inbox.CollectionChanged -= OnChange;
        if (minutes > 0) Hub.Inbox.CollectionChanged += OnChange;
        Refresh();
    }

    static void Tick(object? sender, EventArgs e) => Refresh();

    static void Refresh()
    {
        if (_minutes > 0)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-_minutes);
            Hub.RemoveInboxItems(item => item.Time.ToUniversalTime() <= cutoff);
        }
        Schedule();
    }

    // Não alterar a coleção durante CollectionChanged. Um só timer acorda no próximo vencimento.
    static void OnChange(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();

    static void Schedule()
    {
        if (_timer == null) return;
        _timer.Stop();
        if (_minutes == 0 || Hub.Inbox.Count == 0) return;
        var oldest = Hub.Inbox.Min(item => item.Time.ToUniversalTime());
        var delay = TimeSpan.FromMinutes(_minutes) - (DateTime.UtcNow - oldest);
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(delay.TotalMilliseconds), 1, 86_400_000));
        _timer.Start();
    }
}
