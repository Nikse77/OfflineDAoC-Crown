using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OfflineDaoc.Configuration;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The "Bot Goals Setting" tab. Validation, defaults and the file format belong to the server's
/// <see cref="BotGoalSettings"/>, which the launcher uses as well; this tab edits the fixed battleground
/// count and the solo/group/RvR percentages of every level band.
/// </summary>
public partial class MainWindow
{
    private const int GoalRows = 7;
    private static readonly string[] GoalBrackets =
    [
        "Levels 1–14",
        "15–19 — Abermenai",
        "20–24 — Thidranki",
        "25–29 — Murdaigean",
        "30–35 — Caledonia",
        "Levels 36–49",
        "Level 50",
    ];

    private readonly TextBox[,] _goalValues = new TextBox[GoalRows, 4];
    private readonly TextBlock[] _goalTotals = new TextBlock[GoalRows];
    private BotGoalSettings _goalsSaved = BotGoalSettings.Defaults;
    private bool _goalsLoading, _goalsLoadFailed, _goalsSavedFile;
    private string _goalsNotice = string.Empty;

    private string GoalsPath => Path.Combine(_install.ServerDirectory, BotGoalSettings.FileName);

    private bool GoalsHaveUnsavedChanges => ReadGoalValues() != _goalsSaved || _goalsLoadFailed;

    private void SetUpGoals()
    {
        string[] headings = ["LEVEL BRACKET", "SOLO PVE %", "GROUP PVE %", "RVR %", "BG BOTS", "ROW TOTAL"];
        for (int column = 0; column < headings.Length; column++)
        {
            var heading = new TextBlock { Text = headings[column], Style = (Style)FindResource("CardCaption"), Margin = new Thickness(0, 4, 0, 8) };
            Grid.SetColumn(heading, column);
            GoalsGrid.Children.Add(heading);
        }

        string[] brackets = GoalBrackets;
        for (int row = 0; row < GoalRows; row++)
        {
            var label = new TextBlock { Text = brackets[row], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row + 1);
            GoalsGrid.Children.Add(label);
            for (int column = 0; column < 4; column++)
            {
                var box = new TextBox
                {
                    Style = (Style)FindResource("SearchBox"),
                    Width = 90,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Text = "0",
                    Tag = (row, column),
                };
                box.TextChanged += (_, _) =>
                {
                    if (_goalsLoading) return;
                    _goalsNotice = string.Empty;
                    UpdateGoalsState();
                };
                _goalValues[row, column] = box;
                Grid.SetRow(box, row + 1);
                Grid.SetColumn(box, column + 1);
                GoalsGrid.Children.Add(box);
            }

            _goalTotals[row] = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(_goalTotals[row], row + 1);
            Grid.SetColumn(_goalTotals[row], 5);
            GoalsGrid.Children.Add(_goalTotals[row]);
        }

        GoalsSave.Click += (_, _) => SaveGoals();
        GoalsUndo.Click += (_, _) => LoadGoals();
        GoalsDefaults.Click += (_, _) =>
        {
            SetGoalValues(BotGoalSettings.Defaults);
            _goalsNotice = "Default goals loaded (fixed BG count + percentages). Click Save settings to apply.";
            UpdateGoalsState();
        };
        LoadGoals();
    }

    private int GoalNumber(int row, int column) =>
        Math.Clamp(int.TryParse(_goalValues[row, column].Text.Trim(), out int value) ? value : 0, 0, 100);

    private BotGoalWeights GoalRow(int row) => new(GoalNumber(row, 0), GoalNumber(row, 1), GoalNumber(row, 2), GoalNumber(row, 3));

    private BotGoalSettings ReadGoalValues() => new()
    {
        Levels1To14 = GoalRow(0), Levels15To19 = GoalRow(1), Levels20To24 = GoalRow(2),
        Levels25To29 = GoalRow(3), Levels30To35 = GoalRow(4), Levels36To49 = GoalRow(5), Level50 = GoalRow(6),
    };

    private void SetGoalValues(BotGoalSettings settings)
    {
        _goalsLoading = true;
        BotGoalWeights[] rows =
        [
            settings.Levels1To14, settings.Levels15To19, settings.Levels20To24, settings.Levels25To29,
            settings.Levels30To35, settings.Levels36To49, settings.Level50,
        ];
        for (int row = 0; row < GoalRows; row++)
        {
            _goalValues[row, 0].Text = rows[row].SoloPve.ToString();
            _goalValues[row, 1].Text = rows[row].GroupPve.ToString();
            _goalValues[row, 2].Text = rows[row].RvR.ToString();
            _goalValues[row, 3].Text = rows[row].Battlegrounds.ToString();
        }

        _goalsLoading = false;
    }

    private void LoadGoals()
    {
        try
        {
            _goalsSaved = BotGoalSettings.Load(GoalsPath);
            _goalsSavedFile = File.Exists(GoalsPath);
            _goalsLoadFailed = false;
            _goalsNotice = string.Empty;
            SetGoalValues(_goalsSaved);
        }
        catch (Exception ex)
        {
            _goalsLoadFailed = true;
            SetGoalValues(BotGoalSettings.Defaults);
            _goalsNotice = "Cannot read saved goals: " + ex.Message + " Review these values and Save to repair the settings file.";
        }

        UpdateGoalsState();
    }

    private void SaveGoals()
    {
        try
        {
            BotGoalSettings values = ReadGoalValues();
            values.Save(GoalsPath, _server.IsFullyStopped);
            _goalsSaved = values;
            _goalsSavedFile = true;
            _goalsLoadFailed = false;
            _goalsNotice = "Saved. These goals will apply on the next server start.";
        }
        catch (Exception ex)
        {
            _goalsNotice = "Not saved: " + ex.Message;
        }

        UpdateGoalsState();
    }

    // 1–14 cannot do RvR or battlegrounds; the four low battleground bands cannot do RvR;
    // 36–49 may use Cathal Valley (45–49); level 50 has no battleground bracket.
    private static bool GoalColumnAllowed(int row, int column) =>
        !((row == 0 && column >= 2) || (row is >= 1 and <= 4 && column == 2) || (row == 6 && column == 3));

    private void UpdateGoalsState()
    {
        if (GoalsSave == null) return;
        bool stopped = _server.IsFullyStopped();
        bool valid = true;
        for (int row = 0; row < GoalRows; row++)
        {
            int total = GoalRow(row).Total;
            valid &= total == 100;
            _goalTotals[row].Text = total == 100 ? "100% — ready" : $"{total}% — needs 100%";
            _goalTotals[row].Foreground = total == 100 ? Res("Ok") : Res("Bad");
            for (int column = 0; column < 4; column++)
                _goalValues[row, column].IsEnabled = stopped && GoalColumnAllowed(row, column);
        }

        GoalsSave.IsEnabled = stopped && valid;
        GoalsDefaults.IsEnabled = GoalsUndo.IsEnabled = stopped;
        GoalsStatus.Text = !stopped ? "Locked: stop the server to change bot goals." :
            _goalsNotice.Length > 0 ? _goalsNotice : !valid ? "Not saved. Solo + Group + RvR must total 100%; the BG column is a fixed count." :
            GoalsHaveUnsavedChanges ? "Unsaved changes — click Save settings before starting the server." :
            _goalsSavedFile ? "Saved settings ready. Start the server when ready." :
            "Current default goals shown (fixed BG count + percentages). Click Save settings to enable this goal policy.";
        GoalsStatus.Foreground = stopped && valid && !_goalsLoadFailed ? Res("Gold2") : Res("Bad");
    }
}
