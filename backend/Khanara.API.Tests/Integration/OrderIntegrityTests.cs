using System.Net;
using System.Net.Http.Json;
using System.Text;
using Khanara.API.Data;
using Khanara.API.DTOs;
using Khanara.API.Entities;
using Khanara.API.Services;
using Khanara.API.Tests.Builders;
using Khanara.API.Tests.Helpers;
using Khanara.API.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Stripe;
using PaymentMethod = Khanara.API.Entities.PaymentMethod;

namespace Khanara.API.Tests.Integration;

/// <summary>
/// Order and payment state must stay correct when two writers overlap or Stripe fails.
/// </summary>
public class OrderIntegrityTests(CustomWebApplicationFactory factory) : BaseIntegrationTest(factory)
{
    private const string EaterEmail = "eater@test.com";
    private const string CookEmail = "cook@test.com";
    private const string Password = "TestPass123!@#";

    private async Task<(Order Order, Dish Dish)> CreateOrder(
        OrderStatus status = OrderStatus.Pending,
        PaymentStatus paymentStatus = PaymentStatus.Pending,
        PaymentMethod method = PaymentMethod.Stripe)
    {
        var eater = await AuthHelper.CreateUserAsync(EaterEmail, Password, "Eater");
        var cook = await AuthHelper.CreateUserAsync(CookEmail, Password, "Cook");
        var profile = new CookProfileBuilder().ForUser(cook.Id).WithKitchenName("Kitchen").Build();
        DbContext.CookProfiles.Add(profile);
        await DbContext.SaveChangesAsync();
        var dish = new DishBuilder().WithPortions(10, 8).ForCook(profile.Id).Build();
        DbContext.Dishes.Add(dish);
        await DbContext.SaveChangesAsync();
        var order = new OrderBuilder().ForEater(eater.Id).ForCook(profile.Id).WithStatus(status)
            .WithPaymentMethod(method).WithItem(dish.Id, 2, dish.Price).Build();
        order.PaymentStatus = paymentStatus;
        DbContext.Orders.Add(order);
        await DbContext.SaveChangesAsync();
        return (order, dish);
    }

    private async Task<Order> Reload(int id)
    {
        DbContext.ChangeTracker.Clear();
        return await DbContext.Orders.SingleAsync(o => o.Id == id);
    }

    private async Task<HttpResponseMessage> SendWebhook(Event stripeEvent)
    {
        Factory.MockStripeService
            .Setup(s => s.ConstructWebhookEvent(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(stripeEvent);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Stripe-Signature", "test_signature");
        return await Client.SendAsync(request);
    }

    private static Event Refunded(Charge charge) => new()
    {
        Id = $"evt_{Guid.NewGuid():N}",
        Type = "charge.refunded",
        Data = new EventData { Object = charge }
    };

    [Fact]
    public async Task CancelBasedOnStaleRead_DoesNotOverwriteConcurrentPayment()
    {
        var (order, _) = await CreateOrder();
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await context.Orders.SingleAsync(o => o.Id == order.Id);

        // The payment webhook commits after the cancel request read the order
        await DbContext.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.Status, OrderStatus.Accepted)
            .SetProperty(o => o.PaymentStatus, PaymentStatus.Paid));

        stale.Status = OrderStatus.Cancelled;
        var save = () => context.SaveChangesAsync();

        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
        (await Reload(order.Id)).Status.Should().Be(OrderStatus.Accepted);
    }

    [Fact]
    public async Task AcceptBasedOnStaleRead_DoesNotReviveCancelledOrder()
    {
        var (order, _) = await CreateOrder(method: PaymentMethod.Cash);
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await context.Orders.SingleAsync(o => o.Id == order.Id);

        await DbContext.Orders.Where(o => o.Id == order.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Cancelled));

        stale.Status = OrderStatus.Accepted;
        var save = () => context.SaveChangesAsync();

        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
        (await Reload(order.Id)).Status.Should().Be(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task FailedRefund_IsRetriedByCleanupJob()
    {
        var (order, _) = await CreateOrder(OrderStatus.Accepted, PaymentStatus.Paid);
        order.StripePaymentIntentId = "pi_retry_refund";
        await DbContext.SaveChangesAsync();
        Factory.MockStripeService
            .SetupSequence(s => s.RefundOrderAsync("pi_retry_refund", $"refund-order-{order.Id}"))
            .ThrowsAsync(new StripeException("internal stripe detail"))
            .ReturnsAsync(new Refund { Id = "re_retried" });

        var cook = await CreateAuthenticatedClient(CookEmail, Password, "Cook");
        var response = await cook.PutAsJsonAsync($"/api/orders/{order.Id}/cancel", new CancelOrderDto { Reason = "Sold out" });
        (await response.Content.ReadAsStringAsync()).Should().NotContain("internal stripe detail");
        (await Reload(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);

        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AbandonedOrderCleanupJob>().RunAsync(CancellationToken.None);

        var updated = await Reload(order.Id);
        updated.PaymentStatus.Should().Be(PaymentStatus.Refunded);
        updated.StripeRefundId.Should().Be("re_retried");
    }

    [Fact]
    public async Task CancelPaidOrder_WhenWebhookRecordsTheRefundFirst_Succeeds()
    {
        var (order, _) = await CreateOrder(OrderStatus.Accepted, PaymentStatus.Paid);
        order.StripePaymentIntentId = "pi_race";
        await DbContext.SaveChangesAsync();
        // charge.refunded arrives before the cancel request saves the refund
        Factory.MockStripeService
            .Setup(s => s.RefundOrderAsync("pi_race", $"refund-order-{order.Id}"))
            .Returns(async () =>
            {
                await DbContext.Orders.Where(o => o.Id == order.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Refunded));
                return new Refund { Id = "re_race" };
            });

        var cook = await CreateAuthenticatedClient(CookEmail, Password, "Cook");
        var response = await cook.PutAsJsonAsync($"/api/orders/{order.Id}/cancel", new CancelOrderDto { Reason = "Sold out" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await Reload(order.Id);
        updated.Status.Should().Be(OrderStatus.Cancelled);
        updated.PaymentStatus.Should().Be(PaymentStatus.Refunded);
    }

    [Fact]
    public async Task RefundRetry_WhenStripeAlreadyRefunded_RecordsItAndStopsRetrying()
    {
        var (order, _) = await CreateOrder(OrderStatus.Cancelled, PaymentStatus.Paid);
        order.StripePaymentIntentId = "pi_done";
        await DbContext.SaveChangesAsync();
        Factory.MockStripeService.Setup(s => s.RefundOrderAsync("pi_done", It.IsAny<string>()))
            .ThrowsAsync(new StripeException("done") { StripeError = new StripeError { Code = "charge_already_refunded" } });

        using var scope = Factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<AbandonedOrderCleanupJob>();
        await job.RunAsync(CancellationToken.None);
        await job.RunAsync(CancellationToken.None);

        (await Reload(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Refunded);
        Factory.MockStripeService.Verify(s => s.RefundOrderAsync("pi_done", It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task CreateCheckoutSession_WhenAnotherRequestWins_KeepsFirstSessionAndExpiresSecond()
    {
        var (order, _) = await CreateOrder();
        // A second request stores its session while this one is still talking to Stripe
        Factory.MockStripeService.Setup(s => s.CreateCheckoutSessionAsync(It.IsAny<Order>()))
            .Returns(async () =>
            {
                await DbContext.Orders.Where(o => o.Id == order.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.StripeSessionId, "cs_first"));
                return ("cs_second", "https://checkout.stripe.com/second");
            });

        var client = await CreateAuthenticatedClient(EaterEmail, Password, "Eater");
        var response = await client.PostAsJsonAsync("/api/payments/checkout-session", new CreateCheckoutSessionDto { OrderId = order.Id });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Reload(order.Id)).StripeSessionId.Should().Be("cs_first");
        Factory.MockStripeService.Verify(s => s.ExpireCheckoutSessionAsync("cs_second"), Times.Once);
    }

    [Fact]
    public async Task RefundEventWithoutPaymentIntent_DoesNotTouchUnrelatedOrder()
    {
        var (order, _) = await CreateOrder(method: PaymentMethod.Cash);

        var response = await SendWebhook(Refunded(new Charge { Id = "ch_1", Amount = 500, AmountRefunded = 500 }));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Reload(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    [Fact]
    public async Task PartialRefund_DoesNotMarkOrderRefunded()
    {
        var (order, _) = await CreateOrder(OrderStatus.Accepted, PaymentStatus.Paid);
        order.StripePaymentIntentId = "pi_partial";
        await DbContext.SaveChangesAsync();

        await SendWebhook(Refunded(new Charge { PaymentIntentId = "pi_partial", Amount = 1000, AmountRefunded = 200 }));

        (await Reload(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
    }

    [Fact]
    public async Task CreateReview_ForOwnKitchen_IsRejected()
    {
        var (order, _) = await CreateOrder(OrderStatus.Delivered, method: PaymentMethod.Cash);
        var cookUser = await UserManager.FindByEmailAsync(CookEmail);
        await DbContext.Orders.Where(o => o.Id == order.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.EaterUserId, cookUser!.Id));

        var cook = await CreateAuthenticatedClient(CookEmail, Password, "Cook");
        var response = await cook.PostAsJsonAsync("/api/reviews", new CreateReviewDto { OrderId = order.Id, Rating = 5 });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DbContext.Reviews.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteDish_WithPastOrders_IsRejectedAndKeepsPhotos()
    {
        var (_, dish) = await CreateOrder();
        DbContext.DishPhotos.Add(new DishPhoto { DishId = dish.Id, Url = "https://x.test/a.jpg", PublicId = "keep-me" });
        await DbContext.SaveChangesAsync();
        var cook = await CreateAuthenticatedClient(CookEmail, Password, "Cook");

        var response = await cook.DeleteAsync($"/api/dishes/{dish.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Factory.MockPhotoService.Verify(p => p.DeletePhotoAsync("keep-me"), Times.Never);
    }

    [Fact]
    public async Task DeleteDish_InSomeonesCart_Succeeds()
    {
        var (order, dish) = await CreateOrder();
        DbContext.Orders.Remove(order);
        DbContext.CartItems.Add(new CartItem { UserId = order.EaterUserId, DishId = dish.Id, Quantity = 1 });
        await DbContext.SaveChangesAsync();
        var cook = await CreateAuthenticatedClient(CookEmail, Password, "Cook");

        var response = await cook.DeleteAsync($"/api/dishes/{dish.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DbContext.CartItems.AsNoTracking().AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task UpdateCookProfile_DoesNotRevertConcurrentRating()
    {
        await CreateOrder();
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repository = new CookRepository(context);
        var stale = await context.CookProfiles.SingleAsync();
        await new CookRepository(DbContext).IncrementReviewStatsAsync(stale.Id, 5);

        stale.Bio = "New bio";
        repository.Update(stale);
        await context.SaveChangesAsync();

        var saved = await DbContext.CookProfiles.AsNoTracking().SingleAsync();
        saved.Bio.Should().Be("New bio");
        saved.ReviewCount.Should().Be(1);
        saved.AverageRating.Should().Be(5);
    }

    [Theory]
    [InlineData("/api/dishes?pageNumber=0&pageSize=-1")]
    [InlineData("/api/cooks?pageNumber=-5&pageSize=0")]
    public async Task Paging_OutOfRangeValues_AreClamped(string url)
    {
        await CreateOrder();
        var json = await Client.GetStringAsync(url);
        json.Should().Contain("\"currentPage\":1").And.Contain("\"pageSize\":1,");
    }

    [Fact]
    public async Task Logout_WithExpiredAccessToken_StillEndsTheSession()
    {
        var client = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        var register = await client.PostAsJsonAsync("/api/account/register",
            new RegisterDto { DisplayName = "A", Email = "logout@test.com", Password = Password });
        var cookie = register.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/account/logout");
        logout.Headers.Add("Cookie", cookie); // no Authorization header: the access token has expired
        (await client.SendAsync(logout)).StatusCode.Should().Be(HttpStatusCode.OK);

        var refresh = new HttpRequestMessage(HttpMethod.Post, "/api/account/refresh-token");
        refresh.Headers.Add("Cookie", cookie);
        (await client.SendAsync(refresh)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
