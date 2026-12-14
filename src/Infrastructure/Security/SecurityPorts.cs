using System.Security.Cryptography;
using System.Text;
using TransitRouting.Application.Abstractions;

namespace TransitRouting.Infrastructure.Security;

/// <summary>
/// Validador de API keys basado en lista blanca configurada (env vars / appsettings).
/// Comparación en tiempo constante para evitar timing attacks.
/// </summary>
public sealed class ConfigurationIngestKeyValidator(IEnumerable<string> allowedKeys) : IIngestKeyValidator
{
    private readonly byte[][] _allowed = allowedKeys
        .Where(k => !string.IsNullOrWhiteSpace(k))
        .Select(k => Encoding.UTF8.GetBytes(k.Trim()))
        .ToArray();

    public bool IsValid(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || _allowed.Length == 0)
            return false;

        var candidate = Encoding.UTF8.GetBytes(apiKey.Trim());
        foreach (var allowed in _allowed)
        {
            if (candidate.Length == allowed.Length &&
                CryptographicOperations.FixedTimeEquals(candidate, allowed))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Rate limiter por cliente con ventana fija y contador con expiración.
/// Suficiente para on-premise; reemplazable por una implementación Redis si se escala.
/// </summary>
public sealed class SlidingWindowRateLimiter : ITelemetryRateLimiter
{
    private sealed record CounterSlot(int Count, DateTime WindowStart);

    private readonly Dictionary<string, CounterSlot> _slots = new();
    private readonly object _lock = new();

    public bool TryConsume(string clientId, int maxRequestsPerWindow, TimeSpan window)
    {
        var now = DateTime.UtcNow;

        lock (_lock)
        {
            if (_slots.TryGetValue(clientId, out var slot) && now - slot.WindowStart < window)
            {
                if (slot.Count >= maxRequestsPerWindow)
                    return false;

                _slots[clientId] = slot with { Count = slot.Count + 1 };
                return true;
            }

            _slots[clientId] = new CounterSlot(1, now);

            // Poda ocasional para evitar crecimiento no acotado.
            if (_slots.Count > 10_000)
            {
                foreach (var stale in _slots.Where(kv => now - kv.Value.WindowStart > window).ToList())
                    _slots.Remove(stale.Key);
            }

            return true;
        }
    }
}
