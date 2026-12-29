using System.Windows;
using FischMacroCS.Core;
using FischMacroCS.Vision;

namespace FischMacroCS;

public partial class OpenItemsDialog : Window
{
    public string Search { get; private set; } = "";

    public OpenItemsDialog(Settings settings)
    {
        InitializeComponent();
        SearchBox.Text = settings.OpenItemsSearch;
        SearchBox.SelectAll();
        SearchBox.Focus();
        Help.Text = $"Press {settings.ToggleHotkey.ToUpperInvariant()} or End to stop.";
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (OpenableText.Usable(SearchBox.Text) is not { } search)
        {
            Help.Text = $"Enter 3 to {OpenableText.MaximumLength} letters, digits or spaces.";
            return;
        }
        Search = search;
        DialogResult = true;
    }
}
