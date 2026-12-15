using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Payments;

/// <summary>
/// Asks the Bakong Open API (National Bank of Cambodia) whether a KHQR code was paid, by the code's MD5:
/// POST /v1/check_transaction_by_md5 with the merchant's bearer token.
/// The token comes from the Bakong developer portal and must be renewed before it expires.
/// </summary>
internal sealed class BakongKhqrGateway(HttpClient http, string token) : IKhqrGateway
{
    public const string DefaultBaseUrl = "https://api-bakong.nbc.gov.kh/";

    // Bakong's errorCode for "no transaction with this MD5 yet".
    private const int NotFound = 1;

    public async Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/check_transaction_by_md5")
        {
            Content = JsonContent.Create(new { md5 }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new GatewayUnavailableException("Bakong could not be reached.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GatewayUnavailableException("Bakong did not answer in time.", ex);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new GatewayUnavailableException(
                    $"Bakong refused the request ({(int)response.StatusCode}). The token may have expired; renew it on the Bakong developer portal. " +
                    "Bakong may also refuse calls from outside Cambodia.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GatewayUnavailableException($"Bakong answered {(int)response.StatusCode}.");
            }

            return Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        }
    }

    /// <summary>
    /// Reads Bakong's answer: { responseCode, responseMessage, errorCode, data: { hash, fromAccountId, toAccountId, currency, amount, ... } }.
    /// responseCode 0 with data means paid; errorCode 1 means not paid yet; anything else is treated as "could not tell".
    /// </summary>
    public static GatewayCheck Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new GatewayUnavailableException("Bakong sent an answer that is not JSON.", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            var responseCode = Int(root, "responseCode");
            var errorCode = Int(root, "errorCode");
            var message = Text(root, "responseMessage") ?? "no message";

            if (responseCode == 0 && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                var amount = data.TryGetProperty("amount", out var a) ? Amount(a) : null;
                return new GatewayCheck(
                    Paid: true,
                    TransactionRef: Text(data, "hash"),
                    Amount: amount,
                    Currency: Text(data, "currency")?.ToUpperInvariant(),
                    ToAccount: Text(data, "toAccountId"),
                    RawJson: json);
            }

            if (errorCode == NotFound)
            {
                return GatewayCheck.NotPaid;
            }

            throw new GatewayUnavailableException($"Bakong could not check the payment (errorCode {errorCode?.ToString(CultureInfo.InvariantCulture) ?? "none"}: {message}).");
        }
    }

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Bakong sends the amount as a JSON number (for example 25 or 25.5). Rounded to cents, like the booking total.
    private static decimal? Amount(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetDecimal(out var d) => decimal.Round(d, 2, MidpointRounding.AwayFromZero),
        JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => decimal.Round(d, 2, MidpointRounding.AwayFromZero),
        _ => null,
    };
}
