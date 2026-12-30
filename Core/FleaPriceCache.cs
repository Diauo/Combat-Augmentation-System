using System.Text.Json;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>Raid-local, polled from Update. Only the HTTP transport runs asynchronously.</summary>
internal sealed class FleaPriceCache(Func<string, string, Task<string>> post, Action<string> warn)
{
    // SPT 5.0 /client/items/prices returns static prices, NOT the live Ragfair average.
    private const string Endpoint = "/client/ragfair/itemMarketPrice";
    private const float Lifetime = 60f;
    private const float RequestSpacing = 0.2f;
    private const int MaxPending = 2;
    private readonly Dictionary<string, (double Price, float Until)> _quotes = new();
    private readonly record struct Result(double Price, string? Error);
    private readonly List<(string Id, Task<Result> Response, float Started)> _pending = new();
    private float _nextRequest;
    private float _nextWarning;

    internal void Poll(float now)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var (id, response, started) = _pending[i];
            if (!response.IsCompletedSuccessfully) continue;
            _pending.RemoveAt(i);
            if (now >= started + Lifetime) continue;
            var result = response.Result; // completed; never wait on the game thread
            if (result.Error == null)
            {
                _quotes[id] = (result.Price, started + Lifetime);
                continue;
            }
            _quotes[id] = (0, now + 15f);
            _nextRequest = now + 5f;
            if (now < _nextWarning) continue;
            _nextWarning = now + 60f;
            warn($"[CAS] Flea quote unavailable ({result.Error}); loot queries will retry.");
        }
    }

    internal bool TryGet(string id, float now, out double price)
    {
        price = 0;
        if (_quotes.TryGetValue(id, out var quote) && quote.Until > now)
        {
            price = quote.Price;
            return price > 0;
        }
        // No queue: templates outside the current scan never generate deferred requests.
        if (now < _nextRequest || _pending.Count >= MaxPending) return false;
        foreach (var entry in _pending)
            if (entry.Id == id) return false;

        _nextRequest = now + RequestSpacing;
        _pending.Add((id, FetchAsync(id), now));
        return false;
    }

    // Observe transport errors even when a raid ends before the next poll. No Unity access here.
    private async Task<Result> FetchAsync(string id)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { templateId = id });
            string json = await post(Endpoint, body).ConfigureAwait(false);
            return new Result(ParseAverage(json), null);
        }
        catch (Exception ex)
        {
            return new Result(0, ex.GetType().Name);
        }
    }

    private static double ParseAverage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("err", out var error) && error.GetInt32() != 0)
            throw new JsonException("Ragfair request failed");
        var data = root.TryGetProperty("data", out var body) ? body : root;
        if (!data.TryGetProperty("avg", out var avg)) throw new JsonException("Missing Ragfair average");
        if (avg.ValueKind == JsonValueKind.Null) return 0;
        double value = avg.GetDouble();
        return double.IsFinite(value) && value > 0 ? value : 0;
    }
}
