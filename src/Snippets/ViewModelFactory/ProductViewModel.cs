namespace Snippets.ViewModelFactory
{
    // begin-snippet: view-model-factory-product-view-model
    public class ProductViewModel
    {
        public required string ProductId { get; set; }
        public decimal ProductPrice { get; set; }
        public string? ProductName { get; set; }
        public string? ProductDescription { get; set; }
    }
    // end-snippet
}