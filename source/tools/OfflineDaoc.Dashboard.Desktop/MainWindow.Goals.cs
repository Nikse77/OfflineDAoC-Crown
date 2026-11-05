using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OfflineDaoc.Configuration;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The "Bot Goals Setting" tab. Validation, defaults and the file format belong to the server's
/// <see cref="BotGoalSettings"/>, which the launcher uses as well; this tab only edits the twelve percentages.
/// </summary>
public partial class MainWindow
{
    private readonly TextBox[,] _goalValues = new TextBox[3, 4];
    private readonly TextBlock[] _goalTotals = new TextBlock[3];
    private readonly DispatcherTimer _goalsPoll = new() { Interval = TimeSpan.FromSeconds(2) };
    private BotGoalSettings _goalsSaved = BotGoalSettings.Defaults;
    private bool _goalsLoading, _goalsLoadFailed, _goalsSavedFile;
    private string _goalsNotice = string.Empty;

    private string GoalsPath => Path.Combine(_install.ServerDirectory, BotGoalSettings.FileName);

    private bool GoalsHaveUnsavedChanges => ReadGoalValues() != _goalsSaved || _goalsLoadFailed;

    private void SetUpGoals()
    {
        string[] headings = ["LEVEL BRACKET", "SOLO PVE %", "GROUP PVE %", "RVR %", "BATTLEGROUNDS %", "ROW TOTAL"];
        for (int column = 0; column < headings.Length; column++)
        {
            var heading = new TextBlock { Text = headings[column], Style = (Style)FindResource("CardCaption"), Margin = new Thickness(0, 4, 0, 8) };
            Grid.SetColumn(heading, column);
            GoalsGrid.Children.Add(heading);
        }

        string[] brackets = ["Levels 1–19", "Levels 20–49", "Level 50"];
        for (int row = 0; row < 3; row++)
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
            _goalsNotice = "Default percentages loaded. Click Save settings to apply.";
            UpdateGoalsState();
        };
        LoadGoals();
        _goalsPoll.Tick += (_, _) => UpdateGoalsState();
        _goalsPoll.Start();
    }

    private int GoalNumber(int row, int column) =>
        Math.Clamp(int.TryParse(_goalValues[row, column].Text.Trim(), out int value) ? value : 0, 0, 100);

    private BotGoalWeights GoalRow(int row) => new(GoalNumber(row, 0), GoalNumber(row, 1), GoalNumber(row, 2), GoalNumber(row, 3));

    private BotGoalSettings ReadGoalValues() => new() { Levels1To19 = GoalRow(0), Levels20To49 = GoalRow(1), Level50 = GoalRow(2) };

    private void SetGoalValues(BotGoalSettings settings)
    {
        _goalsLoading = true;
        BotGoalWeights[] rows = [settings.Levels1To19, settings.Levels20To49, settings.Level50];
        for (int row = 0; row < 3; row++)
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

    private void UpdateGoalsState()
    {
        if (GoalsSave == null) return;
        bool stopped = _server.IsFullyStopped();
        bool valid = true;
        for (int row = 0; row < 3; row++)
        {
            int total = GoalRow(row).Total;
            valid &= total == 100;
            _goalTotals[row].Text = total == 100 ? "100% — ready" : $"{total}% — needs 100%";
            _goalTotals[row].Foreground = total == 100 ? Res("Ok") : Res("Bad");
            // Levels 1–19 have no RvR and level 50 has no battleground bracket.
            for (int column = 0; column < 4; column++)
                _goalValues[row, column].IsEnabled = stopped && !(row == 0 && column == 2) && !(row == 2 && column == 3);
        }

        GoalsSave.IsEnabled = stopped && valid;
        GoalsDefaults.IsEnabled = GoalsUndo.IsEnabled = stopped;
        GoalsStatus.Text = !stopped ? "Locked: stop the server to change bot goals." :
            _goalsNotice.Length > 0 ? _goalsNotice : !valid ? "Not saved. Adjust each row to exactly 100%." :
            GoalsHaveUnsavedChanges ? "Unsaved changes — click Save settings before starting the server." :
            _goalsSavedFile ? "Saved settings ready. Start the server when ready." :
            "Current default percentages shown. Click Save settings to enable this goal policy (including back-to-back RvR).";
        GoalsStatus.Foreground = stopped && valid && !_goalsLoadFailed ? Res("Gold2") : Res("Bad");
    }
}
