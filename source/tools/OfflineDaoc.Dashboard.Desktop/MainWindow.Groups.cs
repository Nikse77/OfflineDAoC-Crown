using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The "Active Groups" tab: every party of playerbots the server reports (PvE and RvR), with its phase,
/// shared goal, route status, leader, puller, town and the meet-up or task clock.
/// </summary>
public partial class MainWindow
{
    private readonly List<TextBlock> _groupMemberLabels = [];
    private readonly List<(TextBlock Label, BotRow Bot)> _memberCountdowns = [];
    private readonly List<(TextBlock Label, BotRow Bot)> _taskCountdowns = [];

    private void SetUpGroups()
    {
        GroupSearch.TextChanged += (_, _) => ApplyGroupSearch();
        GroupSearch.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) { GroupSearch.Clear(); e.Handled = true; }
            if (e.Key == System.Windows.Input.Key.Enter) { ApplyGroupSearch(); e.Handled = true; }
        };
        GroupSearchClear.Click += (_, _) => GroupSearch.Clear();
    }

    private static string GroupMemberText(BotRow member)
    {
        var badges = new List<string>();
        if (!string.IsNullOrWhiteSpace(member.GroupRole))
            badges.Add(member.GroupRole.ToUpperInvariant());
        if (member.Name.Equals(member.GroupLeaderName, StringComparison.OrdinalIgnoreCase))
            badges.Add("LEADER");
        if (member.Name.Equals(member.GroupPullerName, StringComparison.OrdinalIgnoreCase))
            badges.Add("PULLER");
        string role = badges.Count == 0 ? string.Empty : "  " + string.Join(" ", badges.Select(badge => $"[{badge}]"));
        return $"{member.NameWithMeetUpTimer}{role}   •   Level {member.Level} {member.ClassName}   •   {member.ZoneName}";
    }

    // Theme.xaml: the same brushes colour the rows of Active Population and Realm Events.
    private Brush RealmGroupBrush(string realm) => Res(realm switch
    {
        "Albion" => "AlbRow",
        "Midgard" => "MidRow",
        "Hibernia" => "HibRow",
        _ => "NoRealmRow",
    });

    private void RenderActiveGroups()
    {
        _groupMemberLabels.Clear();
        _memberCountdowns.Clear();
        _taskCountdowns.Clear();
        GroupsHost.Children.Clear();
        if (_groups.Count == 0)
        {
            GroupsHost.Children.Add(new TextBlock
            {
                Text = "No active playerbot groups in the current snapshot.\nGroups appear here after matchmaking and disappear after disbanding.",
                TextAlignment = TextAlignment.Center,
                Foreground = Res("Muted"),
                FontStyle = FontStyles.Italic,
                Margin = new Thickness(0, 24, 0, 0),
            });
        }
        else
        {
            int number = 1;
            foreach (GroupRow group in _groups.OrderBy(row => row.Realm).ThenBy(row => row.GroupId, StringComparer.OrdinalIgnoreCase))
                GroupsHost.Children.Add(BuildGroupCard(group, number++));
        }

        ApplyGroupSearch();
    }

    private void ApplyGroupSearch()
    {
        // Works entirely on the last snapshot: no database query, refresh or card construction while typing.
        if (GroupsHost == null) return;
        string query = GroupSearch.Text.Trim();
        FrameworkElement? first = null;
        FrameworkElement? exact = null;
        int matches = 0;
        foreach (UIElement child in GroupsHost.Children)
        {
            if (child is not FrameworkElement { Tag: GroupRow group } card) continue;
            bool visible = query.Length == 0 ||
                group.Realm.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                group.Members.Any(member => member.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                            member.ZoneName.Contains(query, StringComparison.OrdinalIgnoreCase));
            card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) continue;
            matches++;
            first ??= card;
            if (query.Length > 0 && group.Members.Any(member => member.Name.Equals(query, StringComparison.OrdinalIgnoreCase)))
                exact ??= card;
        }

        foreach (TextBlock label in _groupMemberLabels)
        {
            bool hit = query.Length > 0 && label.Tag is string name && name.Contains(query, StringComparison.OrdinalIgnoreCase);
            label.Background = hit ? new SolidColorBrush(Color.FromRgb(105, 79, 30)) : Brushes.Transparent;
            label.Foreground = hit ? Res("Gold2") : Res("Fg");
        }

        GroupSearchStatus.Text = query.Length == 0 ? $"{matches} groups" : matches == 0
            ? "No group matches that bot, zone or faction in the snapshot."
            : $"{matches} matching group{(matches == 1 ? string.Empty : "s")}";
        if (query.Length > 0 && (exact ?? first) is FrameworkElement target)
            target.BringIntoView();
    }

    private Border BuildGroupCard(GroupRow group, int number)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string levels = group.Members.Count == 0 ? "—" : group.Members.Min(member => member.Level) == group.Members.Max(member => member.Level)
            ? group.Members[0].Level.ToString()
            : $"{group.Members.Min(member => member.Level)}–{group.Members.Max(member => member.Level)}";

        var roster = new StackPanel { Margin = new Thickness(8, 6, 8, 8), Visibility = Visibility.Collapsed };
        foreach (BotRow member in group.Members.OrderBy(member => member.Level).ThenBy(member => member.Name, StringComparer.OrdinalIgnoreCase))
        {
            var memberLabel = new TextBlock
            {
                Tag = member.Name,
                Text = GroupMemberText(member),
                Foreground = Res("Fg"),
                FontSize = 12.5,
                Padding = new Thickness(6, 4, 6, 4),
            };
            roster.Children.Add(memberLabel);
            _groupMemberLabels.Add(memberLabel);
            _memberCountdowns.Add((memberLabel, member));
        }

        var details = new StackPanel { Margin = new Thickness(0), Background = new SolidColorBrush(Color.FromRgb(44, 38, 29)) };
        // Arrived meetup members intentionally have no personal deadline. Do not choose one of those rows as
        // the card's clock owner or the group falsely displays 0:00 while other members still have time remaining.
        BotRow? timerOwner = group.Phase == "Meeting up"
            ? group.Members.Where(member => member.AssemblyRemainingMilliseconds.HasValue)
                .OrderByDescending(member => member.AssemblyRemainingMilliseconds)
                .FirstOrDefault()
            : group.Members.FirstOrDefault();
        if (timerOwner != null)
        {
            var timerLabel = new TextBlock
            {
                Text = timerOwner.GroupTimerText,
                Foreground = Res("Gold2"),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Margin = new Thickness(13, 10, 10, 0),
            };
            details.Children.Add(timerLabel);
            _taskCountdowns.Add((timerLabel, timerOwner));
        }

        details.Children.Add(new TextBlock
        {
            Text = $"LEADER: {group.LeaderName}\nTOWN: {group.RendezvousName}\nPULLER: {group.PullerName}\n\n" +
                   $"{group.Phase.ToUpperInvariant()}\n\n{group.SharedGoal}\n\n{group.Status}",
            Foreground = new SolidColorBrush(Color.FromRgb(214, 196, 151)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(13, 10, 10, 10),
        });
        Grid.SetColumn(details, 0);
        Grid.SetRow(details, 1);
        Grid.SetColumnSpan(details, 2);

        var toggle = new Button
        {
            Content = $"SHOW MEMBERS ({group.Members.Count})",
            Style = (Style)FindResource("GoldButton"),
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        toggle.Click += (_, _) =>
        {
            bool show = roster.Visibility != Visibility.Visible;
            roster.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(details, show ? 1 : 0);
            Grid.SetColumnSpan(details, show ? 1 : 2);
            toggle.Content = show ? "HIDE MEMBERS" : $"SHOW MEMBERS ({group.Members.Count})";
        };

        string leader = string.IsNullOrWhiteSpace(group.LeaderName) ? "—" : group.LeaderName;
        string headingText = $"GROUP {number}  •  {group.Realm.ToUpperInvariant()}  •  LEADER {leader}  •  {group.LeaderZone}  •  " +
                             $"{group.Members.Count} PLAYERBOT{(group.Members.Count == 1 ? string.Empty : "S")}  •  LEVELS {levels}";
        var headingLabel = new TextBlock
        {
            Text = headingText,
            ToolTip = headingText,
            Foreground = Res("Gold2"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var headingPanel = new DockPanel();
        DockPanel.SetDock(toggle, Dock.Right);
        headingPanel.Children.Add(toggle);
        headingPanel.Children.Add(headingLabel);
        var heading = new Border
        {
            Background = RealmGroupBrush(group.Realm),
            Padding = new Thickness(10, 8, 10, 8),
            Child = headingPanel,
        };
        Grid.SetColumnSpan(heading, 2);
        grid.Children.Add(heading);

        Grid.SetRow(roster, 1);
        grid.Children.Add(roster);
        grid.Children.Add(details);

        return new Border
        {
            Tag = group,
            Child = grid,
            Background = new SolidColorBrush(Color.FromRgb(35, 31, 26)),
            BorderBrush = Res("Line"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 9),
        };
    }

    /// <summary>Repaints the clocks of the visible cards from the published deadlines.</summary>
    private void TickGroupClocks()
    {
        foreach (var (label, bot) in _memberCountdowns)
            label.Text = GroupMemberText(bot);
        foreach (var (label, bot) in _taskCountdowns)
            label.Text = bot.GroupTimerText;
    }
}
