namespace Khanara.API.SignalR;

/// <summary>
/// Who is viewing which order, in memory (registered as a singleton). Tracked per
/// connection, so a user with two tabs open stays online when one of them closes.
/// </summary>
public class OrderPresenceTracker
{
    private readonly Lock _lock = new();

    // connectionId → (orderId → userId)
    private readonly Dictionary<string, Dictionary<int, string>> _connections = [];

    public void UserJoined(int orderId, string userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(connectionId, out var orders))
                _connections[connectionId] = orders = [];
            orders[orderId] = userId;
        }
    }

    public void UserLeft(int orderId, string userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(connectionId, out var orders)) return;
            orders.Remove(orderId);
            if (orders.Count == 0) _connections.Remove(connectionId);
        }
    }

    /// <summary>
    /// Removes a connection that dropped without calling LeaveOrder. Returns the
    /// (orderId, userId) pairs it was viewing so callers can broadcast updated presence.
    /// </summary>
    public IReadOnlyList<(int OrderId, string UserId)> RemoveConnection(string connectionId)
    {
        lock (_lock)
        {
            return _connections.Remove(connectionId, out var orders)
                ? orders.Select(o => (o.Key, o.Value)).ToList()
                : [];
        }
    }

    public bool HasJoined(int orderId, string connectionId)
    {
        lock (_lock)
            return _connections.TryGetValue(connectionId, out var orders) && orders.ContainsKey(orderId);
    }

    public bool IsViewing(int orderId, string userId)
    {
        lock (_lock)
            return _connections.Values.Any(o => o.TryGetValue(orderId, out var viewer) && viewer == userId);
    }
}
