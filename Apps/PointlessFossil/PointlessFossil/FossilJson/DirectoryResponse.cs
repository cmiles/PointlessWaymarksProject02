using System.Text.Json;
using System.Text.Json.Serialization;

namespace PointlessFossil.FossilJson;

public class DirectoryResponse
{
    public string Command { get; set; } = string.Empty;
    public string Fossil { get; set; } = string.Empty;
    public required DirectoryPayload Payload { get; set; }
    public int ProcTimeMs { get; set; }
    public int ProcTimeUs { get; set; }

    [JsonConverter(typeof(UnixEpochDateTimeOffsetConverter))]
    public DateTimeOffset Timestamp { get; set; }

    private static async Task FetchEntriesRecursively(string localRepositoryDirectory, string directory, string commit, List<DirectoryEntry> allEntries)
    {
        var responseString = await FossilJsonHelpers.RunJsonCommandlineRequest($"dir --checkin {commit}{(string.IsNullOrWhiteSpace(directory) ? "" : $" --name {directory}")}", localRepositoryDirectory);
        var directoryResponse =
            JsonSerializer.Deserialize<DirectoryResponse>(responseString, FossilJsonHelpers.JsonOptions);

        if (directoryResponse?.Payload.Entries != null)
            foreach (var entry in directoryResponse.Payload.Entries)
            {
                entry.FullName = directoryResponse.Payload.Name == "/"
                    ? entry.Name
                    : $"{directoryResponse.Payload.Name}\\{entry.Name}";

                if (allEntries.Any(x => x.IsDir == entry.IsDir && x.FullName == entry.FullName)) continue;

                allEntries.Add(entry);
                if (entry.IsDir)
                {
                    var fullDir =
                        string.IsNullOrWhiteSpace(directoryResponse.Payload.Name) ||
                        directoryResponse.Payload.Name == "/"
                            ? entry.Name
                            : $"{directoryResponse.Payload.Name}/{entry.Name}";
                    await FetchEntriesRecursively(localRepositoryDirectory, fullDir, commit, allEntries);
                }
            }
    }

    public static async Task<List<DirectoryEntry>> GetAllEntries(string localRepositoryDirectory, string commit)
    {
        var allEntries = new List<DirectoryEntry>();
        await FetchEntriesRecursively(localRepositoryDirectory, "", commit, allEntries);
        return allEntries;
    }
}
