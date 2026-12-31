using System.Security.Claims;
using Khanara.API.Controllers;
using Khanara.API.DTOs;
using Khanara.API.Entities;
using Khanara.API.Interfaces;
using Khanara.API.Services;
using Khanara.API.SignalR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;

namespace Khanara.API.Tests.Unit;

public class OrderCancelBroadcastTests
{
    [Fact]
    public async Task CancelOrder_TellsEveryoneViewingTheOrder()
    {
        var order = new Order { Id = 7, EaterUserId = "eater", Status = OrderStatus.Pending };
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.OrderRepository.GetOrderByIdAsync(7)).ReturnsAsync(order);
        uow.Setup(u => u.Complete()).ReturnsAsync(true);
        var group = new Mock<IClientProxy>();
        var hub = new Mock<IHubContext<OrderHub>>();
        hub.Setup(h => h.Clients.Group("order-7")).Returns(group.Object);
        var controller = new OrdersController(uow.Object,
            new OrderNotificationService(hub.Object, NullLogger<OrderNotificationService>.Instance),
            Mock.Of<IStripeService>(), NullLogger<OrdersController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "eater")], "test"))
                }
            }
        };

        await controller.CancelOrder(7, new CancelOrderDto { Reason = "Changed my mind" });

        group.Verify(g => g.SendCoreAsync("OrderStatusChanged",
            It.Is<object?[]>(a => ((OrderStatusChangedDto)a[0]!).NewStatus == "Cancelled"),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
