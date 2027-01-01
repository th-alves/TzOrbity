using System.Windows.Automation;

namespace TzOrbity;

/// <summary>
/// Antes de fechar a ilha com o microfone do Discord silenciado por ela. Não promete nem que ele continua mudo nem que reabre: quem
/// decide isso é o Discord. Só lembra de conferir.
/// </summary>
internal sealed class LeaveCallDialog : Window
{
    internal const string Head = "Você está mudo no Discord", Text = "Ao fechar a ilha, confira o microfone no Discord antes de falar.";

    static LeaveCallDialog? _open;
    readonly Border _frame = new() { Background = K.Card, BorderBrush = K.CardStroke, BorderThickness = new Thickness(1) };
    internal Button Back { get; }
    internal Button Leave { get; }
    internal bool Agreed { get; private set; }

    /// <summary>Verdadeiro = pode fechar. Um segundo pedido só traz para a frente o que já está na tela.</summary>
    internal static bool Ask()
    {
        if (_open != null) { _open.Activate(); return false; }
        var w = _open = new LeaveCallDialog();
        try
        {
            if (Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(x => x.IsVisible) is { } owner) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            w.ShowDialog();
            return w.Agreed;
        }
        finally { _open = null; }
    }

    internal LeaveCallDialog()
    {
        Title = Head;
        ScreenCapture.Watch(this);
        Icon = AppIcon.Window();
        Width = 392; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true; ShowInTaskbar = false;
        Background = K.Card; Foreground = K.Fg; FontFamily = K.Font;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        var words = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var head = SettingsUi.Wrapped(Head, 16, K.Fg, true);
        AutomationProperties.SetHeadingLevel(head, AutomationHeadingLevel.Level1);
        words.Children.Add(head);
        words.Children.Add(SettingsUi.Wrapped(Text, 13, K.Dim).M(0, 4, 0, 0));

        var top = K.Cols("auto", "*");
        top.Children.Add(new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = K.CardStrong, BorderBrush = K.CardStrokeHi, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, Child = Ico.Make("mic-off", 22, Brushes.White, 1.9)
        });
        top.Children.Add(words.At(col: 1));

        Back = SettingsUi.MakeButton("Voltar", Close);
        Leave = SettingsUi.MakeButton("Fechar ilha", () => { Agreed = true; Close(); });
        Leave.Margin = new Thickness(8, 0, 0, 0);
        Leave.Background = K.Accent; Leave.BorderBrush = Brushes.Transparent;
        ((TextBlock)Leave.Content).Foreground = K.Ink;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(Back); buttons.Children.Add(Leave);

        var body = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        body.Children.Add(top); body.Children.Add(buttons);
        var aurora = new Aurora { Opacity = .5 };
        var all = new Grid();
        all.Children.Add(aurora); all.Children.Add(body);
        _frame.Child = all;
        Content = _frame;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        SourceInitialized += (_, _) => PasswordWindow.Dress(this, _frame);
        Loaded += (_, _) => { Leave.Focus(); aurora.Show(true, true); if (!CallArt.Calm) K.FadeIn(body, 0, 6); };
    }
}
