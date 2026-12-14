using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RigControl.ViewModels;

namespace RigControl.Views;

public partial class VoiceView : UserControl
{
    public VoiceView() => InitializeComponent();

    private VoiceViewModel Vm => (VoiceViewModel)DataContext;

    /// <summary>Añadir VoiceAttack a los hangares (lo hace la ventana principal: hangar.json es de la pantalla Hangar).</summary>
    public event Action? AddToHangarsRequested;

    private void TestVoice_Click(object sender, RoutedEventArgs e) => Vm.TestVoice();

    private async void DownloadVoice_Click(object sender, RoutedEventArgs e) => await Vm.DownloadVoiceAsync();

    private async void Install_Click(object sender, RoutedEventArgs e) => await Vm.InstallAsync();

    private void AddToHangars_Click(object sender, RoutedEventArgs e) => AddToHangarsRequested?.Invoke();

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Vm.StagingDir);
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Vm.StagingDir}\"") { UseShellExecute = true });
    }
}
