using System.ComponentModel.DataAnnotations;

namespace Khanara.API.Entities;

public class Order
{
    public int Id { get; set; }
    public required string EaterUserId { get; set; }
    public int CookProfileId { get; set; }
    // Status and PaymentStatus are written by the eater, the cook, the Stripe webhook and
    // the cleanup job. The concurrency check makes a save based on a stale read fail (409)
    // instead of overwriting, for example, a payment that has just been confirmed.
    [ConcurrencyCheck]
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    [ConcurrencyCheck]
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    public FulfillmentType FulfillmentType { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime? ScheduledFor { get; set; }
    public string? Notes { get; set; }
    // Set only for FulfillmentType.Delivery
    public string? DeliveryAddress { get; set; }
    public string? DeliveryZipCode { get; set; }
    public string? CancellationReason { get; set; }
    public string? StripeSessionId { get; set; }
    public string? StripePaymentIntentId { get; set; }
    public string? StripeRefundId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AppUser EaterUser { get; set; } = null!;
    public CookProfile CookProfile { get; set; } = null!;
    public ICollection<OrderItem> Items { get; set; } = [];
    public ICollection<Message> Messages { get; set; } = [];
}
