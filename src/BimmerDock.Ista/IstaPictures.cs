using Microsoft.Data.Sqlite;

namespace BimmerDock.Ista;

/// <summary>A picture or film of a page.</summary>
/// <param name="Link">How the page refers to it ("G1").</param>
/// <param name="Id">For <see cref="IstaContents.ReadStream"/>.</param>
/// <param name="Film">".mp4", ".wmv" or, for a picture, "".</param>
public sealed record IstaPicture(string Link, long Id, string Film);

/// <summary>Which pictures and films the pages have.</summary>
public static class IstaPictures
{
    /// <param name="pages">The control numbers of the pages (XEP_IOCONTENTS.ID).</param>
    /// <returns>The pictures by the control number of their page.</returns>
    public static ILookup<long, IstaPicture> Read(IstaSource source, IReadOnlySet<long> pages, CancellationToken cancel)
    {
        using var connection = source.Open(IstaSource.Index);
        var known = new Dictionary<long, (long Content, string Film)>();
        foreach (var row in connection.Rows("SELECT ID, CONTENT_ENGB, INFORMATIONSFORMAT FROM XEP_INFOSEGMENTS WHERE CONTENT_ENGB IS NOT NULL"))
        {
            string? film = row.Text(2) is var format && format.Contains("PNG") ? "" : format.Contains("MP4") ? ".mp4" : format.Contains("WMV") ? ".wmv" : null;
            if (film != null)
                known[row.Long(0)] = (row.Long(1), film);
        }
        // One by one: joining the two tables takes SQLite minutes
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT LINKID, BAUSTEINID FROM XEP_REFINFOSEGMENTS WHERE ID = $id";
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        var result = new List<(long Page, IstaPicture Picture)>();
        foreach (long page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            id.Value = page;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1) || !known.TryGetValue(reader.GetInt64(1), out var segment))
                    continue;
                // A picture that is on the page more than once has all its links in one row: "G7,G12,G16"
                foreach (string link in reader.GetString(0).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    result.Add((page, new IstaPicture(link, segment.Content, segment.Film)));
            }
        }
        return result.ToLookup(r => r.Page, r => r.Picture);
    }
}
