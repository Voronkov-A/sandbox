using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Albuminator.Configuration;

namespace Albuminator.Services.Processes;

public sealed record SpendingReceipt(string Key, int InputEstimate, int MaximumOutput, decimal PendingEstimateUsd,
    decimal? UsageCostUsd = null, int? InputTokens = null, int? OutputTokens = null, bool QuotaRejected = false);
public sealed record SpendingSummary(decimal EstimatedSpentUsd, decimal PendingEstimateUsd, decimal ProjectTotalUsd);

public sealed class ProjectSpending
{
    private readonly AlbumProcessContext _context;
    private readonly AiSpendingSettings _settings;
    private readonly Dictionary<string, SpendingReceipt> _receipts = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ProjectSpending(AlbumProcessContext context, AiSpendingSettings settings)
    { _context = context; _settings = settings; }

    public SpendingSummary Summary => new(_receipts.Values.Sum(receipt => receipt.UsageCostUsd ?? 0),
        _receipts.Values.Where(receipt => receipt.UsageCostUsd is null && !receipt.QuotaRejected).Sum(receipt => receipt.PendingEstimateUsd),
        _context.Checkpoint.PreviousProjectSpentUsd + _receipts.Values.Sum(receipt => receipt.UsageCostUsd ?? 0));

    public async Task RestoreAsync(CancellationToken cancellationToken)
    {
        var directory = _context.Store.PathFor("spending");
        if (Directory.Exists(directory))
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                var receipt = await _context.Store.ReadAsync<SpendingReceipt>("spending/" + Path.GetFileName(path), cancellationToken);
                if (receipt is not null) _receipts[receipt.Key] = receipt;
            }
        await PublishAsync(cancellationToken);
        await CheckWarningsAsync(cancellationToken);
    }

    public static string Key(string operationId, string customId, string attemptScope = "") => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(operationId + "|" + customId + "|" + attemptScope)));

    public async Task PrepareAsync(string customId, JsonElement body, CancellationToken cancellationToken, string attemptScope = "")
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (body.GetProperty("model").GetString() != _settings.PricingModel)
                throw new InvalidOperationException("The request model does not match aiSpending.pricingModel.");
            var key = Key(_context.OperationId, customId, attemptScope);
            if (!_receipts.TryGetValue(key, out var receipt))
            {
                // This is a queue estimate, not billed usage or a spending cap. Avoid another image
                // upload just to count tokens; the completed response supplies actual token usage.
                var input = EstimateInput(body);
                var output = body.GetProperty("max_output_tokens").GetInt32();
                receipt = new SpendingReceipt(key, input, output, Price(input, output, 0, 0));
            }
            else if (receipt.QuotaRejected) receipt = receipt with { QuotaRejected = false };
            _receipts[key] = receipt;
            await _context.Store.WriteAsync($"spending/{key}.json", receipt, cancellationToken);
            await PublishAsync(cancellationToken);
            await CheckWarningsAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task RecordAsync(string line, CancellationToken cancellationToken, string attemptScope = "")
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var id = root.GetProperty("custom_id").GetString();
            if (id is null) return;
            var key = Key(_context.OperationId, id, attemptScope);
            if (!_receipts.TryGetValue(key, out var receipt) || receipt.UsageCostUsd is not null) return;
            if (ProviderErrors.IsQuota(root)) receipt = receipt with { QuotaRejected = true };
            else if (root.TryGetProperty("response", out var response) && response.ValueKind == JsonValueKind.Object &&
                response.TryGetProperty("body", out var body) && body.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                var input = usage.GetProperty("input_tokens").GetInt32();
                var output = usage.GetProperty("output_tokens").GetInt32();
                if (input < 0 || output < 0) return;
                var cached = 0;
                var written = 0;
                if (usage.TryGetProperty("input_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object)
                {
                    if (details.TryGetProperty("cached_tokens", out var cachedValue)) cachedValue.TryGetInt32(out cached);
                    if (details.TryGetProperty("cache_write_tokens", out var writtenValue)) writtenValue.TryGetInt32(out written);
                }
                if (cached < 0 || written < 0 || cached + written > input) return;
                receipt = receipt with { InputTokens = input, OutputTokens = output, UsageCostUsd = Price(input, output, cached, written) };
            }
            else return; // Unknown usage remains explicitly pending, never silently treated as free.
            _receipts[key] = receipt;
            await _context.Store.WriteAsync($"spending/{key}.json", receipt, cancellationToken);
            await PublishAsync(cancellationToken);
            await CheckWarningsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { /* Provider output validation reports malformed responses without exposing private JSON. */ }
        finally { _gate.Release(); }
    }

    private async Task CheckWarningsAsync(CancellationToken cancellationToken)
    {
        var summary = Summary;
        var next = _context.Project.ApprovedThroughUsd < _settings.FirstWarningUsd
            ? _settings.FirstWarningUsd : _context.Project.ApprovedThroughUsd + _settings.WarningStepUsd;
        while (summary.ProjectTotalUsd + summary.PendingEstimateUsd >= next)
        {
            await _context.AskAsync(new ProcessPrompt(ProcessPromptKind.Spending, $"Album spending alert: ${next:0.00}",
                $"Estimated project spending from reported usage: ${summary.ProjectTotalUsd:0.00}. " +
                $"Queued or planned work is estimated at another ${summary.PendingEstimateUsd:0.00}. " +
                $"Continue beyond ${next:0.00}? Pausing saves your progress; already submitted work may still incur charges."), cancellationToken);
            await _context.SaveAccountingAsync(summary.EstimatedSpentUsd, summary.PendingEstimateUsd, next, cancellationToken);
            next += _settings.WarningStepUsd;
        }
    }

    private Task PublishAsync(CancellationToken cancellationToken)
    {
        var summary = Summary;
        return _context.SaveAccountingAsync(summary.EstimatedSpentUsd, summary.PendingEstimateUsd, cancellationToken: cancellationToken);
    }

    private decimal Price(int input, int output, int cached, int written)
    {
        var longInput = input > _settings.LongContextThresholdTokens ? _settings.LongContextInputMultiplier : 1;
        var longOutput = input > _settings.LongContextThresholdTokens ? _settings.LongContextOutputMultiplier : 1;
        return (((input - cached - written) * _settings.InputUsdPerMillionTokens + cached * _settings.CachedInputUsdPerMillionTokens +
            written * _settings.CacheWriteUsdPerMillionTokens) * longInput + output * _settings.OutputUsdPerMillionTokens * longOutput)
            * _settings.BillingMultiplier / 1_000_000m;
    }

    private static int EstimateInput(JsonElement body)
    {
        var textBytes = 0;
        var images = 0;
        Count(body);
        return Math.Max(1, textBytes / 3 + images * 1024);
        void Count(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (value.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "input_image") { images++; return; }
                foreach (var property in value.EnumerateObject()) { textBytes += property.Name.Length; Count(property.Value); }
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Count(item);
            else if (value.ValueKind == JsonValueKind.String) textBytes += Encoding.UTF8.GetByteCount(value.GetString()!);
        }
    }
}
