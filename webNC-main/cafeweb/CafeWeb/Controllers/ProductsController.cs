using Microsoft.AspNetCore.Mvc;
using CafeWeb.Models;

namespace CafeWeb.Controllers;

public class ProductsController : Controller
{
    private readonly ProductRepository _productRepository;

    public ProductsController(ProductRepository productRepository)
    {
        _productRepository = productRepository;
    }

    public IActionResult Index()
    {
        var products = _productRepository.GetProducts();
        return View(products);
    }

    public IActionResult Details(int id)
    {
        var product = _productRepository.GetProduct(id);
        if (product is null)
        {
            return NotFound();
        }

        return View(product);
    }
}
