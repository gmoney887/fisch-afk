using System.Runtime.InteropServices;
using System.Windows;

namespace FischMacroCS;

public partial class CrateSummaryDialog : Window
{
    public CrateSummaryDialog(string outcome, string summary)
    {
        InitializeComponent();
        Outcome.Text = outcome;
        Summary.Text = summary;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Summary.Text); }
        catch (ExternalException) { } // Another program holds the clipboard; the text stays selectable.
    }
}
