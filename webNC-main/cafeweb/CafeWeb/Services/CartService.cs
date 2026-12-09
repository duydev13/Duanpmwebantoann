using System.Text.Json;
using CafeWeb.Models;

namespace CafeWeb.Services;

public static class CartService
{
    public const int MinQuantity = 1;
    public const int MaxQuantityPerItem = 50;
    private const string SessionKey = "CartItems";

    public static List<CartItem> GetCartItems(HttpContext context)
    {
        var json = context.Session.GetString(SessionKey);
        if (string.IsNullOrEmpty(json))
        {
            return new List<CartItem>();
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<CartItem>>(json) ?? new List<CartItem>();
            // Lọc các mục bất thường đề phòng dữ liệu session bị biến đổi
            return items.Where(x => x.Quantity >= MinQuantity && x.Price >= 0).ToList();
        }
        catch
        {
            return new List<CartItem>();
        }
    }

    public static void SaveCartItems(HttpContext context, List<CartItem> items)
    {
        context.Session.SetString(SessionKey, JsonSerializer.Serialize(items));
    }

    public static void AddToCart(HttpContext context, CoffeeProduct product, int quantity)
    {
        var safeQuantity = Math.Clamp(quantity, MinQuantity, MaxQuantityPerItem);
        var items = GetCartItems(context);
        var existing = items.FirstOrDefault(x => x.ProductId == product.Id);
        if (existing is not null)
        {
            existing.Quantity = Math.Min(existing.Quantity + safeQuantity, MaxQuantityPerItem);
            existing.Price = product.Price;
            existing.Name = product.Name;
        }
        else
        {
            items.Add(new CartItem
            {
                ProductId = product.Id,
                Name = product.Name,
                Price = product.Price,
                Quantity = safeQuantity
            });
        }

        SaveCartItems(context, items);
    }

    public static void RemoveFromCart(HttpContext context, int productId)
    {
        var items = GetCartItems(context);
        items.RemoveAll(item => item.ProductId == productId);
        SaveCartItems(context, items);
    }

    public static void ClearCart(HttpContext context)
    {
        context.Session.Remove(SessionKey);
    }
}
