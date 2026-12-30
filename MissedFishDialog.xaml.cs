using System.Runtime.InteropServices;
using System.Windows;
using FischMacroCS.Core;

namespace FischMacroCS;

public partial class MissedFishDialog : Window
{
    private readonly MissedFishLog _log;

    internal MissedFishDialog(MissedFishLog log)
    {
        InitializeComponent();
        _log = log;
        Summary.Text = MissedFishLog.Summary(log.Load());
    }

    private void Pictures_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _log.Folder, UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Unable to open the pictures: " + ex.Message); }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Summary.Text); }
        catch (ExternalException) { } // Another program holds the clipboard; the text stays selectable.
    }
}
