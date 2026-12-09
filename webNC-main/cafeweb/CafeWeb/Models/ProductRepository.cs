using CafeWeb.Data;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Models;

public class ProductRepository
{
    private readonly CafeDbContext _db;

    public ProductRepository(CafeDbContext db)
    {
        _db = db;
    }

    public static IReadOnlyList<CoffeeProduct> SeedProducts =>
    [
        new CoffeeProduct
        {
            Name = "Cà Phê Muối",
            Description = "Sự kết hợp hoàn hảo giữa lớp kem muối béo ngậy và cà phê đậm đà.",
            Price = 2000m,
            ImageUrl = "https://images.unsplash.com/photo-1514432324607-a09d9b4aefdd?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Bạc Xỉu Bọt Biển",
            Description = "Nhiều sữa, ít cà phê, phủ lớp bọt biển mịn màng, ngọt ngào dễ chịu.",
            Price = 2000m,
            ImageUrl = "https://images.unsplash.com/photo-1572442388796-11668a67e53d?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Espresso Nguyên Bản",
            Description = "Chiết xuất tinh túy từ hạt Arabica Cầu Đất, đánh thức mọi giác quan.",
            Price = 40000m,
            ImageUrl = "https://images.unsplash.com/photo-1511920170033-f8396924c348?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Cold Brew Cam Sả",
            Description = "Cà phê ủ lạnh thanh mát, kết hợp cùng hương cam sả giải nhiệt mùa hè.",
            Price = 55000m,
            ImageUrl = "https://images.unsplash.com/photo-1513558161293-cdaf765ed2fd?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Trà Đào Cam Sả",
            Description = "Giải nhiệt tức thì với trà đào ngọt thanh, cam tươi và sả thơm nồng.",
            Price = 45000m,
            ImageUrl = "https://images.unsplash.com/photo-1499638673689-79a0b5115d87?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Trà Sữa Trân Châu",
            Description = "Trà sữa hồng trà đậm vị, kết hợp cùng trân châu đen dai giòn sần sật.",
            Price = 40000m,
            ImageUrl = "https://images.unsplash.com/photo-1558857563-b371033873b8?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Bánh Croissant Bơ",
            Description = "Bánh sừng bò ngàn lớp thơm lừng mùi bơ Pháp, nướng nóng hổi.",
            Price = 30000m,
            ImageUrl = "https://images.unsplash.com/photo-1509440159596-0249088772ff?auto=format&fit=crop&w=800&q=80"
        },
        new CoffeeProduct
        {
            Name = "Bánh Tiramisu Ý",
            Description = "Bánh ngọt mềm mịn với hương cà phê đậm đà và phô mai béo ngậy.",
            Price = 45000m,
            ImageUrl = "https://images.unsplash.com/photo-1571115177098-24ec42ed204d?auto=format&fit=crop&w=800&q=80&v=4"
        }
    ];

    public IEnumerable<CoffeeProduct> GetProducts() =>
        _db.Products.AsNoTracking().OrderBy(p => p.Id).ToList();

    public CoffeeProduct? GetProduct(int id) =>
        _db.Products.AsNoTracking().FirstOrDefault(p => p.Id == id);

    public CoffeeProduct AddProduct(CoffeeProduct product)
    {
        _db.Products.Add(product);
        _db.SaveChanges();
        return product;
    }

    public bool UpdateProduct(CoffeeProduct updated)
    {
        var existing = _db.Products.FirstOrDefault(p => p.Id == updated.Id);
        if (existing is null)
        {
            return false;
        }

        existing.Name = updated.Name;
        existing.Description = updated.Description;
        existing.Price = updated.Price;
        existing.ImageUrl = updated.ImageUrl;
        _db.SaveChanges();
        return true;
    }

    public CoffeeProduct? DeleteProduct(int id)
    {
        var existing = _db.Products.FirstOrDefault(p => p.Id == id);
        if (existing is null)
        {
            return null;
        }

        _db.Products.Remove(existing);
        _db.SaveChanges();
        return existing;
    }
}
