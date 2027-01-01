using System.Windows.Automation;

namespace TzOrbity;

/// <summary>A mini ilha do download (<see cref="DownloadMini"/>): quando aparece, onde fica e o que diz.</summary>
public sealed partial class IslandWindow
{
    DownloadMini? _dlMini;
    bool _dlOn;

    void UpdateDownload(bool on)
    {
        _dlOn = on;
        SyncDownload();
        if (!on || _dlMini is not { IsVisible: true } mini) return;
        var dm = Svc.Downloads;
        mini.Dot.Dress(MiniFill(), _outline.Stroke);      // a cor da ilha muda com a música e com o que está atrás dela
        Tell(mini.Dot, S.Animate);
        string tip = dm.JustFinished ? "Download concluído"
            : (dm.Count > 1 ? $"{dm.Count} downloads" : dm.FirstName) + (dm.TotalSpeed > 1024 ? "\n" + DownloadMonitor.FormatSpeed(dm.TotalSpeed) : "") + "\nClique para abrir a pasta";
        if (!Equals(mini.Dot.ToolTip, tip)) mini.Dot.ToolTip = tip;
        AutomationProperties.SetName(mini.Dot, dm.JustFinished ? "Download concluído" : dm.Progress is { } p ? $"Download em {p:P0}, {DownloadMonitor.FormatBytes(dm.TotalBytes)} de {DownloadMonitor.FormatBytes(dm.Expected ?? 0)}" : "Download em andamento");
    }

    static void Tell(DownloadDot dot, bool animate)
    {
        var dm = Svc.Downloads;
        dot.Set(dm.Progress, dm.TotalBytes, dm.Expected ?? 0, dm.JustFinished, animate, !S.Animate || Eco.Active || Game.QuietAnimations);
    }

    /// <summary>
    /// Só existe ao lado da pílula parada: com a ilha aberta, em aviso, arrastada ou escondida, sai de cena e volta
    /// depois. Enquanto a pílula muda de largura, ela acompanha.
    /// </summary>
    void SyncDownload()
    {
        if (RenderOnly || _closed) return;
        bool place = SidesReady, fresh = _dlMini is not { IsVisible: true };
        // Quem está no lugar sai primeiro; o próximo entra quando ele fica livre.
        if (fresh && !(DownloadOn && place && _agMini is not { IsVisible: true })) return;
        if (!place)
        {
            // A ilha cresce por cima dela: volta para dentro sem sair do lugar.
            if (SidesFold) _dlMini!.Dot.Exit(true); else DropDownload();
            return;
        }
        if (_dlMini == null)
        {
            _dlMini = new DownloadMini();
            _dlMini.Dot.Gone += () => { if (!DownloadOn || _st != St.Collapsed) DropDownload(true); SyncAgentMini(); SyncCallMini(); };
            _dlMini.Dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenDownloads(); };
        }
        var dot = _dlMini.Dot;
        if (fresh) { dot.Dress(MiniFill(), _outline.Stroke); Tell(dot, false); }
        _dlLeft = PutRight(_dlMini, fresh);
        if (!DownloadOn) dot.Exit(S.Animate);
        else if (fresh || dot.Leaving) dot.Enter(S.Animate);      // outro download pode começar enquanto ela voltava
    }

    /// <summary>Prévias: o corpo da pílula dentro da janela e a cor da mini ilha.</summary>
    internal (Rect Body, Brush Fill, Brush Rim) ShotPill()
    {
        SetState(St.Collapsed, true); RefreshMini(); UpdateLayout();
        var (w, h) = IslandDip();
        return (new Rect(BodyLeft(w), BodyTop, w, h), MiniFill(), _outline.Stroke);
    }
    internal void ShotOpen(bool open) => SetState(open ? St.Expanded : St.Collapsed);
    internal DownloadDot? LiveDot => _dlMini is { IsVisible: true } mini ? mini.Dot : null;

    void DropDownload(bool forget = false)
    {
        if (_dlMini == null) return;
        _dlMini.Dot.Halt();
        if (forget || !_dlOn) _dlMini.Dot.Forget();
        if (_dlMini.IsVisible) _dlMini.Hide();
    }

    static void OpenDownloads()
    {
        try { if (Directory.Exists(S.DownloadsPath)) Process.Start(new ProcessStartInfo(Native.Explorer) { ArgumentList = { S.DownloadsPath } })?.Dispose(); }
        catch (Exception e) { Log.Write(e); }
    }
}
