using System.IO;
using System.Windows;
using FischMacroCS.Core;

namespace FischMacroCS;

public partial class AppraisalDialog : Window
{
    public string ItemName => ItemBox.Text.Trim();
    public string Mutation => string.Join(", ", AppraisalWorkflow.Wanted(MutationBox.Text));
    private string _questioned = "";
    public int Limit { get; private set; }

    public AppraisalDialog(Settings settings)
    {
        InitializeComponent();
        ItemBox.Text = settings.AppraisalItem;
        MutationBox.Text = settings.AppraisalMutation;
        LimitBox.Text = settings.AppraisalLimit.ToString();
        TallyBox.Text = AppraisalTally.Summary(AppraisalTally.Load(Path.Combine(AppDataPaths.Storage, AppraisalTally.FileName)), Environment.NewLine);
        Help.Text = $"Press {settings.ToggleHotkey.ToUpperInvariant()} or End to stop.";
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (ItemName.Length == 0 || Mutation.Length == 0 || !int.TryParse(LimitBox.Text, out var limit) || limit < 0)
        {
            Help.Text = "Enter an item, at least one mutation, and a whole-number limit of 0 or more.";
            return;
        }
        // A misspelled mutation never turns up. New ones appear with every event, though, so ask only once.
        var unknown = AppraisalWorkflow.Wanted(Mutation).Where(m => !AppraisalWorkflow.Modifiers.Contains(m, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (unknown.Length > 0 && _questioned != Mutation)
        {
            _questioned = Mutation;
            Help.Text = string.Join(" ", unknown.Select(m => $"“{m}” is not a mutation the app knows." +
                (AppraisalWorkflow.Suggest(m) is string close ? $" Did you mean {close}?" : ""))) + " To use it as it is, choose Start appraising again.";
            return;
        }
        Limit = limit;
        DialogResult = true;
    }
}
