using System.Reflection;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;

namespace TzOrbity.Tests;

static partial class Program
{
    /// <summary>Uma tecla segurada vale uma vez, como nos controles do Windows.</summary>
    static void HeldKeyTests()
    {
        Console.WriteLine("tecla segurada");
        if (Application.Current == null) _ = new Application();
        var shutdown = Application.Current!.ShutdownMode;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var host = new Grid();
        var window = new Window { Content = host, Width = 400, Height = 300, Left = -30000, Top = -30000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        var repeat = typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
        // A primeira batida e as repetições que o Windows manda com a tecla no fundo.
        void Hold(UIElement on, Key key, int repeats)
        {
            for (int i = 0; i <= repeats; i++)
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
                repeat!.Invoke(e, new object[] { i > 0 });
                on.RaiseEvent(e);
            }
        }
        try
        {
            window.Show();
            Check("o teste consegue imitar a repetição", repeat != null);
            foreach (var key in new[] { Key.Space, Key.Enter })
            {
                var toggle = new SwitchToggle();
                int turns = 0;
                toggle.Toggled += _ => turns++;
                host.Children.Add(toggle);
                Hold(toggle, key, 5);
                Check($"interruptor: {key} segurado vira uma vez", turns == 1 && toggle.IsOn, $"{turns}x");
                Hold(toggle, key, 0);
                Check($"interruptor: {key} de novo desvira", turns == 2 && !toggle.IsOn, $"{turns}x");
            }

            var list = new Dropdown("Saída");
            list.SetItems(new[] { "Uma", "Outra" }, 0, true);
            host.Children.Add(list);
            var popup = (System.Windows.Controls.Primitives.Popup)typeof(Dropdown).GetField("_popup", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(list)!;
            Hold(list, Key.Enter, 3);
            Check("lista: Enter segurado abre e fica aberta", popup.IsOpen);
            list.Close();

            var media = Svc.Media;
            object? Of(string name) => typeof(MediaService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(media);
            // Só sem player nenhum ligado ao processo: o teste não pode mexer no que a pessoa está ouvindo.
            if (Of("_s") == null && Of("_heard") == null)
            {
                var stage = new MediaStage();
                int before = (int)Of("_playAsks")!;
                host.Children.Add(stage);
                Hold(stage, Key.Space, 5);
                int asks = (int)Of("_playAsks")! - before;
                Check("tela cheia: espaço segurado pausa uma vez", asks == 1, $"{asks}x");
                host.Children.Remove(stage);
            }
            else Check("tela cheia: sem player ligado ao teste", false);
        }
        finally { window.Close(); Application.Current.ShutdownMode = shutdown; }
    }
}
