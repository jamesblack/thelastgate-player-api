namespace SeenItems.Api.Servers;

/// <summary>The game servers that may have a catalogue, from the <c>Servers</c> configuration section.</summary>
public sealed class ServerList(IEnumerable<string> serverIds)
{
    private readonly HashSet<string> ids = new(serverIds, StringComparer.Ordinal);

    public bool Contains(string serverId) => ids.Contains(serverId);
}
