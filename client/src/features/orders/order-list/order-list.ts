import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CurrencyPipe, DatePipe } from '@angular/common';
import { finalize } from 'rxjs';
import { OrderService } from '../../../core/services/order-service';
import { AccountService } from '../../../core/services/account-service';
import { Paginator } from '../../../shared/paginator/paginator';
import { Pagination } from '../../../types/pagination';
import { Order, OrderStatus, OrderStatusLabels } from '../../../types/order';

@Component({
  selector: 'app-order-list',
  imports: [RouterLink, CurrencyPipe, DatePipe, Paginator],
  templateUrl: './order-list.html',
})
export class OrderList implements OnInit {
  private orderService = inject(OrderService);
  protected accountService = inject(AccountService);

  protected orders = signal<Order[]>([]);
  protected loading = signal(false);
  protected pagination = signal<Pagination | null>(null);
  protected pageNumber = signal(1);
  protected pageSize = signal(10);
  protected OrderStatusLabels = OrderStatusLabels;
  protected OrderStatus = OrderStatus;

  get isCook() {
    return this.accountService.currentUser()?.roles.includes('Cook') ?? false;
  }

  ngOnInit() {
    this.loadOrders();
  }

  loadOrders() {
    this.loading.set(true);
    const req = this.isCook
      ? this.orderService.getCookOrders(this.pageNumber(), this.pageSize())
      : this.orderService.getEaterOrders(this.pageNumber(), this.pageSize());

    req.pipe(finalize(() => this.loading.set(false))).subscribe({
      next: result => {
        this.orders.set(result.items);
        this.pagination.set(result.metadata);
      },
    });
  }

  onPageChange(event: { pageNumber: number; pageSize: number }) {
    this.pageNumber.set(event.pageNumber);
    this.pageSize.set(event.pageSize);
    this.loadOrders();
  }

  statusBadgeClass(status: OrderStatus): string {
    const map: Record<OrderStatus, string> = {
      [OrderStatus.Pending]:   'badge-warning',
      [OrderStatus.Accepted]:  'badge-info',
      [OrderStatus.Preparing]: 'badge-info',
      [OrderStatus.Ready]:     'badge-success',
      [OrderStatus.Delivered]: 'badge-neutral',
      [OrderStatus.Cancelled]: 'badge-error',
    };
    return map[status] ?? 'badge-ghost';
  }
}
