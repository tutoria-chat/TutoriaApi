using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Export;
using TutoriaApi.Infrastructure.Services;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>
/// Spreadsheet parsing of the student import (.xlsx via ExcelDataReader). Files are built with the
/// repo's own SimpleXlsxWriter. Rows are observed through MassUnenrollFromFileAsync on an empty
/// database: every parsed row comes back as a "not found" error carrying its matrícula and e-mail.
/// </summary>
public class StudentImportServiceTests : IDisposable
{
    private readonly TutoriaDbContext _db;
    private readonly StudentImportService _service;

    public StudentImportServiceTests()
    {
        _db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _service = new StudentImportService(
            _db,
            Mock.Of<ICourseRepository>(),
            Mock.Of<IStudentCourseRepository>(),
            Mock.Of<IStudentImportJobRepository>(),
            Mock.Of<ISubscriptionRepository>(),
            NullLogger<StudentImportService>.Instance,
            new ConfigurationBuilder().Build(),
            Mock.Of<IHttpClientFactory>());
    }

    public void Dispose() => _db.Dispose();

    private static IFormFile Xlsx(IReadOnlyList<string> header, params object?[][] rows)
    {
        var bytes = SimpleXlsxWriter.Write("Alunos", header, rows.Select(r => (IReadOnlyList<object?>)r));
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "alunos.xlsx");
    }

    private Task<StudentMassUnenrollResult> Parse(IFormFile file)
        => _service.MassUnenrollFromFileAsync(universityId: 1, courseId: 1, file);

    [Fact]
    public async Task MassUnenrollFromFileAsync_NormalXlsx_ReadsEveryRow()
    {
        var file = Xlsx(new[] { "Matrícula", "E-mail", "Nome", "Sobrenome" },
            new object?[] { "A001", "ana@uni.br", "Ana", "Silva" },
            new object?[] { "A002", "bruno@uni.br", "Bruno", "Costa" });

        var result = await Parse(file);

        Assert.Equal(2, result.TotalRows);
        Assert.Equal(2, result.NotFoundCount);
        Assert.Equal(new[] { "A001", "A002" }, result.Errors.Select(e => e.Matricula));
        Assert.Equal(new[] { "ana@uni.br", "bruno@uni.br" }, result.Errors.Select(e => e.Email));
    }

    [Fact]
    public async Task MassUnenrollFromFileAsync_HeadersInDifferentOrder_MapsByHeaderName()
    {
        var file = Xlsx(new[] { "Nome", "Email", "Sobrenome", "Matricula" },
            new object?[] { "Ana", "ana@uni.br", "Silva", "A001" });

        var result = await Parse(file);

        var row = Assert.Single(result.Errors);
        Assert.Equal("A001", row.Matricula);
        Assert.Equal("ana@uni.br", row.Email);
    }

    [Fact]
    public async Task MassUnenrollFromFileAsync_BlankRows_AreSkipped()
    {
        var file = Xlsx(new[] { "Matrícula", "E-mail" },
            new object?[] { "A001", "ana@uni.br" },
            new object?[] { null, null },
            new object?[] { "", "   " },
            new object?[] { "A002", "bruno@uni.br" });

        var result = await Parse(file);

        Assert.Equal(2, result.TotalRows);
        Assert.Equal(new[] { "A001", "A002" }, result.Errors.Select(e => e.Matricula));
    }

    [Fact]
    public async Task MassUnenrollFromFileAsync_NumericMatricula_ReadAsPlainDigits()
    {
        var file = Xlsx(new[] { "Matrícula", "E-mail" },
            new object?[] { 2024001, "ana@uni.br" },
            new object?[] { 20249876543L, "bruno@uni.br" });

        var result = await Parse(file);

        Assert.Equal(new[] { "2024001", "20249876543" }, result.Errors.Select(e => e.Matricula));
    }

    [Fact]
    public async Task MassUnenrollFromFileAsync_CellsWithSurroundingSpaces_AreTrimmed()
    {
        var file = Xlsx(new[] { "  Matrícula ", " E-mail  " },
            new object?[] { "  A001  ", "\tana@uni.br  " });

        var result = await Parse(file);

        var row = Assert.Single(result.Errors);
        Assert.Equal("A001", row.Matricula);
        Assert.Equal("ana@uni.br", row.Email);
    }

    [Fact]
    public async Task MassUnenrollFromFileAsync_HeaderOnly_ThrowsNoDataRows()
    {
        var file = Xlsx(new[] { "Matrícula", "E-mail" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => Parse(file));
    }

    [Fact]
    public void ReadFirstSheet_ReturnsTrimmedGridStartingAtHeader()
    {
        var bytes = SimpleXlsxWriter.Write("Alunos", new[] { "Matrícula", "E-mail" },
            new[] { (IReadOnlyList<object?>)new object?[] { 2024001, " ana@uni.br " } });

        var grid = SpreadsheetGridReader.ReadFirstSheet(new MemoryStream(bytes));

        Assert.Equal(2, grid.Count);
        Assert.Equal(new[] { "Matrícula", "E-mail" }, grid[0]);
        Assert.Equal(new[] { "2024001", "ana@uni.br" }, grid[1]);
    }

    [Theory]
    [InlineData(2024001d, null, "2024001")]
    [InlineData(2024001d, "General", "2024001")]
    [InlineData(1E15, null, "1000000000000000")]
    [InlineData(123456789012345d, null, "123456789012345")]
    [InlineData(7d, "000000", "000007")]
    [InlineData(12.5d, null, "12.5")]
    [InlineData(0d, null, "0")]
    public void FormatCell_Numbers_MatchWhatTheSheetShows(double value, string? format, string expected)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            // A pt-BR server must not turn 12.5 into "12,5" or 2024001 into "2.024.001".
            CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
            Assert.Equal(expected, SpreadsheetGridReader.FormatCell(value, format));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FormatCell_OtherTypes()
    {
        Assert.Equal(string.Empty, SpreadsheetGridReader.FormatCell(null));
        Assert.Equal("  x ", SpreadsheetGridReader.FormatCell("  x "));
        Assert.Equal("TRUE", SpreadsheetGridReader.FormatCell(true));
        Assert.Equal("2024-03-01", SpreadsheetGridReader.FormatCell(new DateTime(2024, 3, 1)));
        Assert.Equal("42", SpreadsheetGridReader.FormatCell(42));
    }
}
