using System.Windows.Threading;

namespace TzOrbity;

// O Desfazer de Tarefas, igual ao das Notas. Para tirar: apague este arquivo e as linhas marcadas com "TasksUndo" em
// Ui/Pages/Productivity.cs e Services/InfoServices.cs (e TaskUndoTests, nos testes).

public sealed partial class TasksStore
{
    // As apagadas ficam só na memória, enquanto o Desfazer está à vista: o arquivo já é gravado sem elas, e o lembrete não as encontra.
    readonly Stack<(TaskItem Task, int Index)> _gone = new();
    /// <summary>Quantas tarefas o Desfazer ainda traz de volta.</summary>
    public int Gone => _gone.Count;
    public DateTime GoneAt { get; internal set; }

    void Keep(TaskItem t)
    {
        int index = Items.IndexOf(t);
        if (index < 0) return;
        _gone.Push((t, index)); GoneAt = DateTime.Now;
    }

    /// <summary>Traz de volta a última tarefa apagada, inteira e no lugar em que estava.</summary>
    public TaskItem? Restore()
    {
        if (!_gone.TryPop(out var last)) return null;
        Items.Insert(Math.Min(last.Index, Items.Count), last.Task);
        Save();
        return last.Task;
    }

    public void Forget() => _gone.Clear();
}

sealed partial class TasksView
{
    readonly TextBlock _undoText = K.T("", 12, K.Dim);
    readonly Border _undoBar = new() { Background = K.Raised, BorderBrush = K.Stroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 2, 2, 2), Margin = new Thickness(0, 6, 8, 5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    Button _undoBtn = null!;
    internal readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    long _tapAt = -100000;

    internal bool Offering => _undoBar.Visibility == Visibility.Visible;
    internal string Offer => _undoText.Text;

    /// <summary>A oferta tem uma linha só dela embaixo da lista: por cima, taparia a lixeira da última tarefa.</summary>
    void BuildUndo()
    {
        _undoBtn = K.TextBtn("Desfazer", Undo, false, 12);
        _undoBtn.Height = 26; _undoBtn.Padding = new Thickness(12, 0, 12, 0); _undoBtn.Tag = new CornerRadius(13);
        _undoBtn.Background = K.AccentTint(0x40); _undoBtn.Margin = new Thickness(10, 0, 0, 0);
        _undoBtn.ToolTip = "Trazer a tarefa de volta";
        var undo = new StackPanel { Orientation = Orientation.Horizontal };
        undo.Children.Add(_undoText.Vc());
        undo.Children.Add(_undoBtn);
        _undoBar.Child = undo;
        _listHost.RowDefinitions.Add(new RowDefinition { Height = K.GL("*") });
        _listHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listHost.Children.Add(_undoBar.At(row: 1));
        _undoTimer.Tick += (_, _) =>
        {
            if (!_undoBar.IsMouseOver && !_undoBtn.IsKeyboardFocused) { Svc.Tasks.Forget(); SyncUndo(); }       // com a mão a caminho, espera mais
        };
    }

    /// <summary>Cliques seguidos contam como um só: a lista sobe, e o segundo cairia na lixeira da tarefa de baixo.</summary>
    void Delete(TaskItem t)
    {
        long now = Environment.TickCount64;
        bool again = now - _tapAt < System.Windows.Forms.SystemInformation.DoubleClickTime;
        _tapAt = now;
        if (again) return;
        bool offered = Offering;
        Svc.Tasks.Remove(t);
        SyncUndo();
        if (!offered && Offering && Settings.Current.Animations) Motion.FadeIn(_undoBar, 0, 6);
    }

    internal void Undo()
    {
        bool keys = _undoBtn.IsKeyboardFocused;
        var back = Svc.Tasks.Restore();
        SyncUndo();
        // O botão some: o teclado vai para a tarefa que voltou, e não para o vazio.
        if (keys && !Offering) _list.Children.OfType<Grid>().FirstOrDefault(g => g.Tag == back)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>Apagou e a ilha recolheu, ou trocou de aba: na volta ainda dá tempo.</summary>
    void OfferAgain()
    {
        if (DateTime.Now - Svc.Tasks.GoneAt > TimeSpan.FromMinutes(2)) Svc.Tasks.Forget();
        SyncUndo();
    }

    void SyncUndo()
    {
        int gone = Svc.Tasks.Gone;
        _undoTimer.Stop();
        _undoText.Text = gone > 1 ? $"{gone} tarefas apagadas" : "Tarefa apagada";
        _undoBar.Visibility = gone > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (gone > 0 && _shown) _undoTimer.Start();
    }

    /// <summary>Só para as fotos: três tarefas de exemplo e uma apagada. Nada é gravado.</summary>
    internal void ShowUndo()
    {
        if (!Settings.Ephemeral) return;
        foreach (string text in new[] { "Comprar café", "Enviar o relatório", "Ligar para o dentista" }) Svc.Tasks.Add(text, 1);
        Delete(Svc.Tasks.Items[0]);
        Refresh();
    }
}
