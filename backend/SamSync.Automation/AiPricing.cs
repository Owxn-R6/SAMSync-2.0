namespace SamSync.Automation;

/// <summary>
/// Issue #694: the estimated cost of one AI call, in pounds. Prices per million tokens come from the AiPricing section
/// (appsettings.json, or AiPricing__gpt-4o__InputPerMillionGbp and so on). The longest name the model starts with wins.
/// </summary>
public static class AiPricing
{
    // Deliberately high, so a model nobody has priced pauses AI early rather than late
    private const decimal UnknownInput = 5m, UnknownOutput = 20m;

    public static decimal CostGbp(IConfiguration? configuration, string model, int inputTokens, int outputTokens)
    {
        var price = configuration?.GetSection("AiPricing").GetChildren()
            .Where(s => model.StartsWith(s.Key, StringComparison.OrdinalIgnoreCase))
            .MaxBy(s => s.Key.Length);
        var input = price?.GetValue<decimal?>("InputPerMillionGbp") ?? UnknownInput;
        var output = price?.GetValue<decimal?>("OutputPerMillionGbp") ?? UnknownOutput;
        return (inputTokens * input + outputTokens * output) / 1_000_000m;
    }
}
