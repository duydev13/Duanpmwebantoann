using CafeWeb.Data;
using CafeWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Services;

public class OrderRepository
{
    private readonly CafeDbContext _db;

    public OrderRepository(CafeDbContext db)
    {
        _db = db;
    }

    public IEnumerable<Order> GetAllOrders() =>
        _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .ToList();

    public IEnumerable<Order> GetOrdersByUser(string userEmail)
    {
        var normalized = userEmail.Trim().ToLowerInvariant();
        return _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.UserEmail != null && o.UserEmail.ToLower() == normalized)
            .OrderByDescending(o => o.CreatedAt)
            .ToList();
    }

    public Order? GetOrder(int id) =>
        _db.Orders
            .Include(o => o.Items)
            .FirstOrDefault(o => o.OrderId == id);

    public Order? GetOrderForUser(int id, string userEmail)
    {
        var normalized = userEmail.Trim().ToLowerInvariant();
        return _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefault(o =>
                o.OrderId == id &&
                o.UserEmail != null &&
                o.UserEmail.ToLower() == normalized);
    }

    public Order AddOrder(Order order)
    {
        order.CreatedAt = DateTime.Now;
        _db.Orders.Add(order);
        _db.SaveChanges();
        return order;
    }

    public void UpdateVnPayResult(int orderId, string status, string transactionNo, string responseCode, DateTime? paidAt)
    {
        var order = _db.Orders.FirstOrDefault(o => o.OrderId == orderId);
        if (order is null)
        {
            return;
        }

        order.Status = status;
        order.VnPayTransactionNo = transactionNo;
        order.VnPayResponseCode = responseCode;
        if (paidAt.HasValue)
        {
            order.PaidAt = paidAt.Value;
        }

        _db.SaveChanges();
    }

    public Order? UpdateOrderStatus(int orderId, string newStatus)
    {
        var order = _db.Orders
            .Include(o => o.Items)
            .FirstOrDefault(o => o.OrderId == orderId);
        if (order is null)
        {
            return null;
        }

        order.Status = newStatus;
        _db.SaveChanges();
        return order;
    }
}
