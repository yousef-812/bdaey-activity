using Bdaey.Api.Catalog;
using Xunit;

namespace Bdaey.Api.Tests.Catalog;

/// <summary>
/// The file reader on its own: quoting, the UTF-8 rule, the row limit, and the checks that
/// decide whether a file is importable at all. No database, because none of this needs one.
/// </summary>
public sealed class CatalogCsvTests
{
    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@sum")]
    public void A_Cell_A_Spreadsheet_Would_Run_Is_Neutralised(string value) =>
        Assert.StartsWith("'", Csv.Escape(value), StringComparison.Ordinal);

    [Fact]
    public void A_Cell_That_Is_Only_Data_Is_Left_Alone()
    {
        Assert.Equal("تيشيرت كلاسيك", Csv.Escape("تيشيرت كلاسيك"));
        Assert.Equal("\"a,b\"", Csv.Escape("a,b"));
        Assert.Equal("\"say \"\"hi\"\"\"", Csv.Escape("say \"hi\""));
    }

    [Fact]
    public void A_Quoted_Value_Keeps_Its_Commas_And_Newlines()
    {
        var records = Csv.Parse("a,\"b,c\"\n\"x\ny\",z\n");

        Assert.Equal(2, records.Count);
        Assert.Equal(["a", "b,c"], records[0].Fields);
        Assert.Equal(["x\ny", "z"], records[1].Fields);
    }

    [Fact]
    public void A_File_That_Is_Not_Utf8_Is_Refused()
    {
        var bytes = new byte[] { 0x73, 0x6B, 0x75, 0xFF, 0xFE, 0x0A };
        var exception = Assert.Throws<CsvFormatException>(() => Csv.Decode(bytes));
        Assert.Contains("UTF-8", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_File_Missing_A_Column_Is_Refused_Whole()
    {
        var plan = ImportPlan.Build(
            System.Text.Encoding.UTF8.GetBytes("sku,product_slug\nA,one\n"), includeCost: false);

        Assert.NotNull(plan.Fatal);
        Assert.Contains("product_name_ar", plan.Fatal, StringComparison.Ordinal);
    }

    [Fact]
    public void More_Than_Five_Thousand_Rows_Is_Refused_Whole()
    {
        var builder = new System.Text.StringBuilder("sku,product_slug,product_name_ar,price\n");
        for (var row = 0; row < 5001; row++)
        {
            builder.Append($"SKU-{row},one,منتج,10\n");
        }

        var plan = ImportPlan.Build(System.Text.Encoding.UTF8.GetBytes(builder.ToString()), includeCost: false);

        Assert.NotNull(plan.Fatal);
        Assert.Contains("5000", plan.Fatal, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_Bad_Row_Is_Reported_With_Its_Line()
    {
        var file =
            "sku,product_slug,product_name_ar,price,is_active\n" +
            "SKU-1,one,منتج,10,true\n" +
            "SKU-2,one,منتج,abc,true\n" +
            "SKU-1,one,منتج,10,true\n" +
            ",one,منتج,10,true\n";

        var plan = ImportPlan.Build(System.Text.Encoding.UTF8.GetBytes(file), includeCost: false);

        Assert.Null(plan.Fatal);
        Assert.Equal(3, plan.Errors.Count);
        Assert.Equal(3, plan.Errors[0].Row);
        Assert.Equal(4, plan.Errors[1].Row);
        Assert.Equal(5, plan.Errors[2].Row);
    }

    [Fact]
    public void A_Cost_Column_Needs_The_Cost_Permission()
    {
        var file =
            "sku,product_slug,product_name_ar,price,cost\n" +
            "SKU-1,one,منتج,10,4\n";

        var plan = ImportPlan.Build(System.Text.Encoding.UTF8.GetBytes(file), includeCost: false);

        Assert.Single(plan.Errors);
        Assert.Contains("catalog:cost", plan.Errors[0].Error, StringComparison.Ordinal);

        var allowed = ImportPlan.Build(System.Text.Encoding.UTF8.GetBytes(file), includeCost: true);
        Assert.Empty(allowed.Errors);
        Assert.Single(allowed.Products);
    }

    [Fact]
    public void A_Product_Has_To_Use_The_Same_Options_On_Every_Row()
    {
        var file =
            "sku,product_slug,product_name_ar,price,option1_name,option1_value,option2_name,option2_value\n" +
            "SKU-1,one,منتج,10,المقاس,M,اللون,أسود\n" +
            "SKU-2,one,منتج,10,المقاس,L,,\n";

        var plan = ImportPlan.Build(System.Text.Encoding.UTF8.GetBytes(file), includeCost: false);

        Assert.Single(plan.Errors);
        Assert.Contains("same options", plan.Errors[0].Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Template_Is_Readable_By_The_Importer()
    {
        var plan = ImportPlan.Build(
            System.Text.Encoding.UTF8.GetBytes(ProductImporter.Template()), includeCost: true);

        Assert.Null(plan.Fatal);
        Assert.Empty(plan.Errors);
        Assert.Single(plan.Products);
        Assert.Equal(2, plan.Products[0].Rows.Count);
    }
}
