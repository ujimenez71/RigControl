using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RigControl.ViewModels;

namespace RigControl.Views;

public partial class MonitorView : UserControl
{
    private MonitorViewModel? _vm;

    public MonitorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.FocusInput -= OnFocusInput;
            _vm = DataContext as MonitorViewModel;
            if (_vm is not null) _vm.FocusInput += OnFocusInput;
        };
    }

    private MonitorViewModel Vm => (MonitorViewModel)DataContext;

    private void Reopen_Click(object sender, RoutedEventArgs e) => Vm.Reopen();

    private void ClearLog_Click(object sender, RoutedEventArgs e) => Vm.ClearLog();

    /// <summary>Abre «Fotos de los mandos» en el mando elegido; al cerrarla, vuelve a cargar su foto.</summary>
    private void Photos_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.Selected is not { } device) return;
        new DeviceLayoutWindow(device.Key) { Owner = Window.GetWindow(this) }.ShowDialog();
        Vm.ReloadPhoto();
    }

    /// <summary>
    /// En «Editar nombres», Intro guarda el nombre del campo (y lo deja seleccionado) y Esc vuelve al guardado.
    /// </summary>
    private void Detail_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox box || box.GetBindingExpression(TextBox.TextProperty) is not { } binding) return;
        if (e.Key == Key.Enter) { binding.UpdateSource(); box.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape) { binding.UpdateTarget(); box.SelectAll(); e.Handled = true; }
    }

    /// <summary>Se ha pulsado un control al editar nombres: foco en su campo (tras dibujar, por si cambió el mando elegido).</summary>
    private void OnFocusInput(InputViewModel input)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            ItemsControl list = input switch { AxisViewModel => AxesList, HatViewModel => HatsList, _ => ButtonsEdit };
            if (list.ItemContainerGenerator.ContainerFromItem(input) is not DependencyObject container) return;
            if (FindChild<TextBox>(container) is not { } box) return;
            box.Focus();
            box.SelectAll();
            box.BringIntoView();
        });
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
