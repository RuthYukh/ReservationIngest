using ReservationIngest.Api.Data;
using ReservationIngest.Api.Models;

namespace ReservationIngest.Api.Validation;

/// <summary>Hand-written rules; returns all errors found (empty = valid). No clock dependence.</summary>
public static class IngestRequestValidator
{
    public static IReadOnlyList<string> Validate(IngestRequest request)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.SupplierId)) errors.Add("'supplierId' is required.");
        if (string.IsNullOrWhiteSpace(request.ReservationId)) errors.Add("'reservationId' is required.");
        if (string.IsNullOrWhiteSpace(request.RoomId)) errors.Add("'roomId' is required.");

        if (request.CheckIn is null) errors.Add("'checkIn' is required.");
        if (request.CheckOut is null) errors.Add("'checkOut' is required.");
        if (request.CheckIn is { } ci && request.CheckOut is { } co && co <= ci)
            errors.Add("'checkOut' must be after 'checkIn'.");

        if (request.Price is not { } price) errors.Add("'price' is required.");
        else if (price < 0) errors.Add("'price' must not be negative.");
        else if (!PriceConverter.TryToThousandths(price, out _))
            errors.Add("'price' must have at most 3 decimal places.");

        if (request.UpdatedAtUtc is null) errors.Add("'updatedAtUtc' is required.");

        return errors;
    }
}
