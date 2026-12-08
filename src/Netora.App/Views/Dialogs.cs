using System.Windows;
using System.Windows.Controls;
using Netora.Core;

namespace Netora.App.Views;

/// <summary>A one-line text prompt.</summary>
public sealed class InputDialog : Window
{
    private readonly TextBox _box = new() { MinWidth = 340 };

    private InputDialog(string title, string prompt, string value)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _box.Text = value;
        var ok = Ui.Button("Save", () => { DialogResult = true; }, accent: true);
        ok.IsDefault = true;
        var cancel = Ui.Button("Cancel", () => { DialogResult = false; });
        cancel.IsCancel = true;
        Content = new Border
        {
            Padding = new Thickness(24),
            Child = Ui.V(14, Ui.Text(prompt, 13.5, wrap: true).Also(t => t.MaxWidth = 380), _box,
                         Ui.H(8, ok, cancel).Also(h => h.HorizontalAlignment = HorizontalAlignment.Right))
        };
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    public static string? Ask(Window? owner, string title, string prompt, string value)
    {
        var d = new InputDialog(title, prompt, value) { Owner = owner };
        return d.ShowDialog() == true ? d._box.Text.Trim() : null;
    }
}

/// <summary>Create or edit a data plan.</summary>
public sealed class PlanEditorWindow : Window
{
    private readonly DataPlan _plan;
    private readonly TextBox _name = new();
    private readonly TextBox _limit = new();
    private readonly TextBox _daily = new();
    private readonly ComboBox _reset = new() { MinWidth = 100 };
    private readonly TextBox _warning = new() { Width = 70 };
    private readonly TextBox _critical = new() { Width = 70 };
    private readonly RadioButton _allNets = new() { Content = "All networks", GroupName = "scope" };
    private readonly RadioButton _someNets = new() { Content = "Only these networks:", GroupName = "scope" };
    private readonly StackPanel _netChecks = new() { Margin = new Thickness(24, 4, 0, 0) };
    private readonly CheckBox _enabled = new() { Content = "Alerts and tracking enabled" };
    private readonly TextBlock _error = Ui.Text("", 12.5, brush: Theme.Danger, wrap: true);

    private PlanEditorWindow(DataPlan plan, IReadOnlyList<NetworkRecord> networks, UnitStyle units)
    {
        _plan = plan;
        Title = "Data plan";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _name.Text = plan.Name;
        _limit.Text = ByteFormatter.Format(plan.LimitBytes, units, System.Globalization.CultureInfo.InvariantCulture);
        _daily.Text = plan.DailyLimitBytes is long d ? ByteFormatter.Format(d, units, System.Globalization.CultureInfo.InvariantCulture) : "";
        for (int i = 1; i <= 31; i++) _reset.Items.Add(i);
        _reset.SelectedItem = Math.Clamp(plan.ResetDay, 1, 31);
        _warning.Text = plan.WarningPercent.ToString();
        _critical.Text = plan.CriticalPercent.ToString();
        _enabled.IsChecked = plan.Enabled;
        foreach (var n in networks)
            _netChecks.Children.Add(new CheckBox { Content = $"{n.DisplayName} ({n.Kind})", Tag = n.Key, IsChecked = plan.NetworkKeys.Contains(n.Key), Margin = new Thickness(0, 3, 0, 3) });
        if (networks.Count == 0) _netChecks.Children.Add(Ui.Sub("No networks recorded yet."));
        (plan.NetworkKeys.Count == 0 ? _allNets : _someNets).IsChecked = true;
        _netChecks.IsEnabled = _someNets.IsChecked == true;
        _someNets.Checked += (_, _) => _netChecks.IsEnabled = true;
        _allNets.Checked += (_, _) => _netChecks.IsEnabled = false;

        FrameworkElement Field(string label, UIElement input, string? hint = null) =>
            Ui.V(4, Ui.Text(label, 13, FontWeights.SemiBold), input, hint is null ? null : Ui.Sub(hint, 11.5));

        var save = Ui.Button("Save", Save, accent: true);
        save.IsDefault = true;
        var cancel = Ui.Button("Cancel", () => DialogResult = false);
        cancel.IsCancel = true;

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                Padding = new Thickness(24),
                Child = Ui.V(16,
                    Field("Name", _name),
                    Ui.Columns(16,
                        Field("Monthly allowance", _limit, "e.g. 50 GB, 1.5 TB, 800 MB"),
                        Field("Resets on day", _reset, "Day of the month (31 = last day)")),
                    Ui.Columns(16,
                        Field("Warning at %", _warning),
                        Field("Critical at %", _critical),
                        Field("Daily limit (optional)", _daily, "e.g. 2 GB")),
                    Ui.V(6, Ui.Text("Counts usage on", 13, FontWeights.SemiBold), _allNets, _someNets, _netChecks),
                    _enabled,
                    _error,
                    Ui.H(8, save, cancel).Also(h => h.HorizontalAlignment = HorizontalAlignment.Right))
            }
        };
    }

    private void Save()
    {
        _error.Text = "";
        if (string.IsNullOrWhiteSpace(_name.Text)) { _error.Text = "Please give the plan a name."; return; }
        if (!ByteFormatter.TryParse(_limit.Text, out var limit) || limit <= 0) { _error.Text = "Enter the allowance like “50 GB”."; return; }
        long? daily = null;
        if (!string.IsNullOrWhiteSpace(_daily.Text))
        {
            if (!ByteFormatter.TryParse(_daily.Text, out var dl) || dl <= 0) { _error.Text = "Enter the daily limit like “2 GB”, or leave it empty."; return; }
            daily = dl;
        }
        if (!int.TryParse(_warning.Text, out var warn) || warn is < 1 or > 100 ||
            !int.TryParse(_critical.Text, out var crit) || crit is < 1 or > 100)
        { _error.Text = "Warning and critical must be percentages between 1 and 100."; return; }
        var nets = _someNets.IsChecked == true
            ? _netChecks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList()
            : new List<string>();
        if (_someNets.IsChecked == true && nets.Count == 0) { _error.Text = "Choose at least one network, or select “All networks”."; return; }

        _plan.Name = _name.Text.Trim();
        _plan.LimitBytes = limit;
        _plan.DailyLimitBytes = daily;
        _plan.ResetDay = (int)_reset.SelectedItem;
        _plan.WarningPercent = Math.Min(warn, crit);
        _plan.CriticalPercent = Math.Max(warn, crit);
        _plan.NetworkKeys = nets;
        _plan.Enabled = _enabled.IsChecked == true;
        DialogResult = true;
    }

    public static bool Edit(Window? owner, DataPlan plan, IReadOnlyList<NetworkRecord> networks, UnitStyle units) =>
        new PlanEditorWindow(plan, networks, units) { Owner = owner }.ShowDialog() == true;
}
