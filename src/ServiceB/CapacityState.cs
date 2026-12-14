using System.Text.Json;

namespace ServiceB;

public sealed class CapacityState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _remaining;
    private readonly Dictionary<string, int> _initial;
    private readonly HashSet<string> _released = new(StringComparer.Ordinal);

    public CapacityState()
    {
        var path = ResolveConfigPath();
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var resources = document.RootElement.GetProperty("resources").EnumerateArray()
            .ToDictionary(
                resource => resource.GetProperty("resourceId").GetString()!,
                resource => resource.GetProperty("initialCapacity").GetInt32(),
                StringComparer.Ordinal);
        _initial = new Dictionary<string, int>(resources, StringComparer.Ordinal);
        _remaining = new Dictionary<string, int>(resources, StringComparer.Ordinal);
    }

    public CapacityState(IReadOnlyDictionary<string, int> initialCapacities)
    {
        if (initialCapacities.Count == 0 || initialCapacities.Any(resource => string.IsNullOrWhiteSpace(resource.Key) || resource.Value < 1))
            throw new ArgumentException("At least one named resource with positive capacity is required.", nameof(initialCapacities));

        _initial = new Dictionary<string, int>(initialCapacities, StringComparer.Ordinal);
        _remaining = new Dictionary<string, int>(initialCapacities, StringComparer.Ordinal);
    }

    public bool IsKnown(string resourceId) => _remaining.ContainsKey(resourceId);

    public bool TryGet(string resourceId, out int remaining)
    {
        lock (_gate) return _remaining.TryGetValue(resourceId, out remaining);
    }

    public bool TryReserve(string transactionId, string resourceId, int seats, out int remaining, out string error)
    {
        lock (_gate)
        {
            remaining = 0;
            if (string.IsNullOrWhiteSpace(transactionId)) { error = "transactionId is required."; return false; }
            if (!_remaining.TryGetValue(resourceId, out remaining)) { error = $"Unknown resourceId '{resourceId}'."; return false; }
            if (seats <= 0) { error = "seats must be greater than zero."; return false; }
            if (remaining < seats) { error = $"Insufficient capacity for '{resourceId}'."; return false; }
            remaining -= seats;
            _remaining[resourceId] = remaining;
            error = "";
            return true;
        }
    }

    public bool TryAdjust(string transactionId, string resourceId, int seatDelta, out int remaining, out string error)
    {
        lock (_gate)
        {
            remaining = 0;
            if (!_remaining.TryGetValue(resourceId, out remaining)) { error = $"Unknown resourceId '{resourceId}'."; return false; }
            if (seatDelta == 0) { error = ""; return true; }
            if (seatDelta > 0 && remaining < seatDelta) { error = $"Insufficient capacity for '{resourceId}'."; return false; }
            remaining -= seatDelta;
            if (remaining < 0) { error = $"Insufficient capacity for '{resourceId}'."; return false; }
            _remaining[resourceId] = remaining;
            error = "";
            return true;
        }
    }

    public bool TryRelease(string transactionId, string resourceId, int seats, out int remaining, out string error)
    {
        lock (_gate)
        {
            remaining = 0;
            if (!_remaining.TryGetValue(resourceId, out remaining)) { error = $"Unknown resourceId '{resourceId}'."; return false; }
            if (seats <= 0) { error = "seats must be greater than zero."; return false; }
            if (!_released.Add(transactionId)) { error = $"Enrolment '{transactionId}' was already released."; return false; }
            remaining += seats;
            if (remaining > _initial[resourceId]) remaining = _initial[resourceId];
            _remaining[resourceId] = remaining;
            error = "";
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            foreach (var (resourceId, capacity) in _initial)
                _remaining[resourceId] = capacity;
            _released.Clear();
        }
    }

    private static string ResolveConfigPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "assignment-config.json"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "ServiceA", "assignment-config.json")
        };
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("assignment-config.json was not found.", candidates[0]);
    }
}
