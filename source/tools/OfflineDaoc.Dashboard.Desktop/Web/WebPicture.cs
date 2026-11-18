namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>What one REFRESH read: the roster and world, the exchange listings and the last sales.</summary>
internal sealed record Picture(DashboardSnapshot Snapshot, IReadOnlyList<AuctionRow> Auctions, IReadOnlyList<SaleRow> Sales,
    DateTime UpdatedUtc);

/// <summary>
/// The last picture the web service holds, and the way to renew it. The dashboard does not refresh by itself (owner 2026-11-11), and
/// neither does the service: <see cref="RefreshAsync"/> is the REFRESH button.
/// </summary>
internal sealed class WebPicture
{
    private readonly SnapshotReader _reader;
    private readonly SingleFlight<Picture> _flight = new();
    private volatile Picture? _current;

    public WebPicture(SnapshotReader reader) => _reader = reader;

    public Picture? Current => _current;

    /// <summary>After a keeps-and-relics reset the reader ignores every older rvr-world.json, and the picture held is forgotten.</summary>
    public void NoteKeepRelicReset(DateTime resetUtc)
    {
        _reader.NoteKeepRelicReset(resetUtc);
        _current = null;
    }

    public bool Refreshing => _flight.IsRunning;

    /// <summary>Reads the world as the dashboard's REFRESH does; calls that arrive during a reading share its result.</summary>
    public Task<Picture> RefreshAsync() => _flight.RunAsync(async () =>
    {
        Picture picture = await Task.Run(() =>
        {
            DashboardSnapshot snapshot = _reader.ReadDashboard();
            List<AuctionRow> auctions = _reader.ReadRealmExchange();
            List<SaleRow> sales = _reader.ReadSales();
            return new Picture(snapshot, auctions, sales, DateTime.UtcNow);
        });
        _current = picture;
        return picture;
    });
}
