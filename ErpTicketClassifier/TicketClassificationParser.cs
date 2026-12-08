using System.Text.Json;

namespace ErpTicketClassifier;

public sealed class TicketClassificationParser
{
    private static readonly Dictionary<string, TicketCategory> Categories =
        new(StringComparer.Ordinal)
        {
            ["Billing"] = TicketCategory.Billing,
            ["Access"] = TicketCategory.Access,
            ["Sales"] = TicketCategory.Sales,
            ["Purchasing"] = TicketCategory.Purchasing,
            ["Inventory"] = TicketCategory.Inventory,
            ["Accounting"] = TicketCategory.Accounting,
            ["Reporting"] = TicketCategory.Reporting,
            ["Integration"] = TicketCategory.Integration,
            ["FeatureRequest"] = TicketCategory.FeatureRequest,
            ["Other"] = TicketCategory.Other,
            ["FATTURAZIONE"] = TicketCategory.Billing
        };

    private static readonly Dictionary<string, TicketPriority> Priorities =
        new(StringComparer.Ordinal)
        {
            ["High"] = TicketPriority.High,
            ["Critical"] = TicketPriority.Critical,
            ["Medium"] = TicketPriority.Medium,
            ["Low"] = TicketPriority.Low,
            ["HIGH"] = TicketPriority.High
        };

    public TicketClassificationResult Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TicketClassificationResult.InvalidModelResponse();
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return new TicketClassificationResult.InvalidModelResponse();
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().Count() != 3 ||
                !root.TryGetProperty("category", out var category) ||
                !root.TryGetProperty("priority", out var priority) ||
                !root.TryGetProperty("requiresHumanReview", out var review) ||
                category.ValueKind != JsonValueKind.String ||
                !Categories.TryGetValue(category.GetString()!, out var mappedCategory) ||
                priority.ValueKind != JsonValueKind.String ||
                !Priorities.TryGetValue(priority.GetString()!, out var mappedPriority) ||
                review.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return new TicketClassificationResult.InvalidModelResponse();
            }

            return new TicketClassificationResult.Classified(
                new TicketClassification(mappedCategory, mappedPriority, review.GetBoolean()));
        }
    }
}
