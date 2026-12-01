# Other response formats

By default, ServiceComposer serializes the composed view model as JSON. Some requests need the composed data in another format, e.g., a PDF document rendered from it. The rendering must happen after all the composition handlers have run, once the view model is complete. There are two ways to do that.

## Using an output formatter

With [output formatters](output-formatters-serialization.md) enabled, the view model is written by the MVC output formatter that matches the request's `Accept` header. An output formatter for `application/pdf` renders the composed view model when the client asks for a PDF, and the other requests get JSON as usual.

To render only some routes' view models, give those routes a [strongly typed view model](view-model-factory.md) and check its type in the formatter:

<!-- snippet: response-formats-pdf-output-formatter -->
<a id='snippet-response-formats-pdf-output-formatter'></a>
```cs
public class PdfOutputFormatter : OutputFormatter
{
    public PdfOutputFormatter()
    {
        SupportedMediaTypes.Add("application/pdf");
    }

    // Only invoices can be rendered as PDF
    protected override bool CanWriteType(Type? type) => type == typeof(InvoiceViewModel);

    public override async Task WriteResponseBodyAsync(OutputFormatterWriteContext context)
    {
        var invoice = (InvoiceViewModel)context.Object!;
        await context.HttpContext.Response.Body.WriteAsync(PdfRenderer.Render(invoice));
    }
}
```
<sup><a href='/src/Snippets/ResponseFormats/PdfOutputFormatter.cs#L7-L24' title='Snippet source file'>snippet source</a> | <a href='#snippet-response-formats-pdf-output-formatter' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Register the formatter along with output formatters support:

<!-- snippet: response-formats-output-formatter-registration -->
<a id='snippet-response-formats-output-formatter-registration'></a>
```cs
builder.Services.AddViewModelComposition(options =>
{
    options.ResponseSerialization.UseOutputFormatters = true;
});
builder.Services.AddControllers(options =>
{
    options.OutputFormatters.Add(new PdfOutputFormatter());
});
```
<sup><a href='/src/Snippets/ResponseFormats/Startup.cs#L14-L23' title='Snippet source file'>snippet source</a> | <a href='#snippet-response-formats-output-formatter-registration' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

A request to the invoice route with an `Accept: application/pdf` header gets the PDF.

## Using an endpoint filter

An [endpoint filter](endpoint-filters.md) can call `next`, which runs composition and returns the composed view model, and then return an `IResult` built from it. ServiceComposer executes the result instead of serializing the view model:

<!-- snippet: response-formats-endpoint-filter -->
<a id='snippet-response-formats-endpoint-filter'></a>
```cs
app.MapCompositionHandlers()
    .AddEndpointFilter(async (context, next) =>
    {
        var result = await next(context);
        if (result is InvoiceViewModel invoice
            && context.HttpContext.Request.Query["format"] == "pdf")
        {
            return Results.File(PdfRenderer.Render(invoice), "application/pdf", $"invoice-{invoice.InvoiceId}.pdf");
        }

        return result;
    });
```
<sup><a href='/src/Snippets/ResponseFormats/Startup.cs#L31-L44' title='Snippet source file'>snippet source</a> | <a href='#snippet-response-formats-endpoint-filter' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The filter decides when to use the other format, e.g., from a query string parameter, a header, or the route. See [returning results](endpoint-filters.md#returning-results).

## Which one to use

- Use an output formatter when the format is chosen with content negotiation, through the `Accept` header. Output formatters are the right place for formats that apply to several routes.
- Use an endpoint filter when the format isn't negotiated, e.g., a download link, or when the response needs more than the body, e.g., a file name in the `Content-Disposition` header.

A composition handler can also set a `FileStreamResult` [action result](action-results.md), but it runs concurrently with the other handlers, before the view model is complete: it suits data that a single handler owns, not a rendering of the composed view model.
