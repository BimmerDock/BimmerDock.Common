using Microsoft.Data.Sqlite;

namespace BimmerDock.Ista;

/// <summary>
/// The rules for parts of a page: one page can have a tightening torque for each gearbox. The part has the number of
/// its rule in the attribute "VALIDITYID".
/// </summary>
public static class IstaParts
{
    /// <param name="documents">The numbers of the documents (XEP_INFOOBJECTS.ID).</param>
    /// <returns>
    /// By document, then by VALIDITYID. Documents without such rules are left out, and so are rules that cannot be
    /// read: a part without a rule is for every car the page is for. <see cref="IstaCars.Read"/> has to know these rules too.
    /// </returns>
    public static IReadOnlyDictionary<long, IReadOnlyDictionary<long, IstaRule>> Read(IstaSource source, IEnumerable<long> documents, CancellationToken cancel)
    {
        using var connection = source.Open(IstaSource.Index);
        var result = new Dictionary<long, IReadOnlyDictionary<long, IstaRule>>();
        // An older ISTA may not have it
        if (!connection.HasTable("XEP_RULES_INCLUDE"))
            return result;
        // The table has millions of rows, but few of them are for one document
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT INCLUDED_VALIDITY, RULE FROM XEP_RULES_INCLUDE WHERE ID = $id";
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        var known = new Dictionary<string, IstaRule?>();
        foreach (long document in documents.Distinct())
        {
            cancel.ThrowIfCancellationRequested();
            id.Value = document;
            var parts = new Dictionary<long, IstaRule>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(1))
                    continue;
                byte[] data = reader.GetFieldValue<byte[]>(1);
                string key = Convert.ToHexString(data);
                if (!known.TryGetValue(key, out var rule))
                    known[key] = rule = IstaRule.Parse(data);
                if (rule != null)
                    parts[reader.GetInt64(0)] = rule;
            }
            if (parts.Count > 0)
                result[document] = parts;
        }
        return result;
    }
}
