using Microsoft.Extensions.Configuration;

namespace SamSyncOrbit.Documents;

/// <summary>
/// The supplier's registered details, from configuration so that no real values live in the repository.
/// Templates print them as {{answers.supplier_*}}; an unset value is unanswered, so its row is left out.
/// </summary>
public sealed record SupplierDetails(string? RegisteredName = null, string? CompanyNumber = null, string? RegisteredAddress = null, string? VatNumber = null)
{
    public static SupplierDetails From(IConfiguration configuration) => new(
        configuration["SUPPLIER_REGISTERED_NAME"] ?? configuration["Supplier:RegisteredName"],
        configuration["SUPPLIER_COMPANY_NUMBER"] ?? configuration["Supplier:CompanyNumber"],
        configuration["SUPPLIER_REGISTERED_ADDRESS"] ?? configuration["Supplier:RegisteredAddress"],
        configuration["SUPPLIER_VAT_NUMBER"] ?? configuration["Supplier:VatNumber"]);

    // Configuration wins over anything a document's answers hold under the same key.
    internal void ApplyTo(DocumentRenderContext context)
    {
        foreach (var (key, value) in new[]
        {
            ("supplier_registered_name", RegisteredName),
            ("supplier_company_number", CompanyNumber),
            ("supplier_registered_address", RegisteredAddress),
            ("supplier_vat_number", VatNumber)
        })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                context.Answers.Remove(key);
                context.Scalars.Remove($"answers.{key}");
            }
            else
            {
                context.Answers[key] = [value.Trim()];
                context.Scalars[$"answers.{key}"] = value.Trim();
            }
        }
    }
}
