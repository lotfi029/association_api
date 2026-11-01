using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

int errors = 0;
foreach (string path in args)
{
    using var doc = WordprocessingDocument.Open(path, false);
    var validator = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Microsoft365);
    var found = validator.Validate(doc).ToList();
    Console.WriteLine($"{Path.GetFileName(path)}: {found.Count} error(s)");
    foreach (ValidationErrorInfo e in found.Take(10))
    {
        Console.WriteLine($"  {e.ErrorType} {e.Path?.XPath}: {e.Description}");
    }

    errors += found.Count;
}

return errors == 0 ? 0 : 1;
