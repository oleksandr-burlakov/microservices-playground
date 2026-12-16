namespace Payment.Worker.Models;

public record PaymentOutcome(bool Succeeded, string? Reason = null);