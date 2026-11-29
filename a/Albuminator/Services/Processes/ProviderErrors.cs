using System.Text.Json;

namespace Albuminator.Services.Processes;

public sealed class AiCreditsException() : PhotoAnalysisException("The AI provider reports insufficient credits or an account spending/usage limit.");

public static class ProviderErrors
{
    public static bool IsQuotaCode(string? code) => code is "insufficient_quota" or "billing_hard_limit_reached" or
        "organization_spend_limit_exceeded" or "project_spend_limit_exceeded" or "organization_usage_limit_exceeded";

    public static bool IsQuota(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        if (value.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && IsQuotaCode(code.GetString())) return true;
        if (value.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && IsQuotaCode(type.GetString())) return true;
        foreach (var name in new[] { "error", "response", "body", "errors" })
            if (value.TryGetProperty(name, out var nested) && IsQuota(nested)) return true;
        if (value.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var item in data.EnumerateArray()) if (IsQuota(item)) return true;
        return false;
    }
}
