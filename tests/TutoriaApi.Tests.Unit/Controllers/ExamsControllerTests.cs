using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

/// <summary>Provas controller: status codes and the error codes the dashboard relies on.</summary>
public class ExamsControllerTests
{
    private readonly Mock<IExamService> _service = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private static readonly User Prof = new()
    {
        UserId = 2, Username = "prof", Email = "p@x", FirstName = "A", LastName = "B", UserType = "professor", UniversityId = 10,
    };

    private ExamsController Controller()
    {
        _user.Setup(u => u.GetCurrentUser()).Returns(Prof);
        return new ExamsController(_service.Object, _user.Object, Mock.Of<ILogger<ExamsController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static string Code(IActionResult result)
    {
        var obj = Assert.IsAssignableFrom<ObjectResult>(result);
        var json = JsonSerializer.Serialize(obj.Value);
        return JsonDocument.Parse(json).RootElement.GetProperty("code").GetString()!;
    }

    private static ExamQuestionUpsertRequest Mc() => new()
    {
        Type = "multiple_choice", Text = "Q?", Points = 1, Options = new() { "a", "b" }, CorrectOptionIndex = 0,
    };

    [Fact]
    public async Task List_MissingCourse_Returns400()
        => Assert.IsType<BadRequestObjectResult>(await Controller().List(0));

    [Fact]
    public async Task List_NotContracted_Returns403WithCode()
    {
        _service.Setup(s => s.ListAsync(5, Prof)).ThrowsAsync(new ExamsNotContractedException());
        var result = await Controller().List(5);
        Assert.Equal(403, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Equal("exams_not_contracted", Code(result));
    }

    [Fact]
    public async Task List_OtherUniversity_ReturnsForbid()
    {
        _service.Setup(s => s.ListAsync(5, Prof)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.IsType<ForbidResult>(await Controller().List(5));
    }

    [Fact]
    public async Task Get_Missing_Returns404()
    {
        _service.Setup(s => s.GetAsync(7, Prof)).ReturnsAsync((ExamDetailResult?)null);
        Assert.IsType<NotFoundObjectResult>(await Controller().Get(7));
    }

    [Fact]
    public async Task Get_MapsQuestionsInOrderWithBankMatch()
    {
        var exam = new Exam { Id = 7, CourseId = 5, Title = "P1", AvailabilityMode = "manual" };
        exam.Questions.Add(new ExamQuestion { Id = 2, Position = 2, Type = "open", Text = "B", Points = 2 });
        exam.Questions.Add(new ExamQuestion
        {
            Id = 1, Position = 1, Type = "multiple_choice", Text = "A", Points = 1,
            OptionsJson = "[\"x\",\"y\"]", CorrectOptionIndex = 1, BankMatchQuizId = 42,
        });
        _service.Setup(s => s.GetAsync(7, Prof)).ReturnsAsync(
            new ExamDetailResult(exam, 1, 0, "open", new Dictionary<int, string> { [42] = "Texto do banco" }));

        var ok = Assert.IsType<OkObjectResult>(await Controller().Get(7));
        var dto = Assert.IsType<ExamDetailDto>(ok.Value);
        Assert.Equal(new[] { 1, 2 }, dto.Questions.Select(q => q.Id));
        Assert.Equal(new[] { "x", "y" }, dto.Questions[0].Options);
        Assert.Equal("Texto do banco", dto.Questions[0].BankMatch!.QuestionText);
        Assert.True(dto.HasOpenQuestions);
        Assert.True(dto.Locked);
        Assert.Equal(3, dto.TotalPoints);
    }

    [Fact]
    public async Task AddQuestion_BankMatch_Returns409WithMatch()
    {
        _service.Setup(s => s.AddQuestionAsync(7, It.IsAny<ExamQuestionInput>(), Prof))
            .ThrowsAsync(new ExamBankMatchException(42, "Qual é o prazo?"));
        var result = await Controller().AddQuestion(7, Mc());
        var obj = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal("bank_match", Code(result));
        var json = JsonDocument.Parse(JsonSerializer.Serialize(obj.Value)).RootElement;
        Assert.Equal(42, json.GetProperty("bankMatch").GetProperty("QuizId").GetInt32());
    }

    [Fact]
    public async Task AddQuestion_Locked_Returns409()
    {
        _service.Setup(s => s.AddQuestionAsync(7, It.IsAny<ExamQuestionInput>(), Prof)).ThrowsAsync(new ExamLockedException());
        var result = await Controller().AddQuestion(7, Mc());
        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal("exam_locked", Code(result));
    }

    [Fact]
    public async Task AddQuestion_Invalid_Returns400()
    {
        _service.Setup(s => s.AddQuestionAsync(7, It.IsAny<ExamQuestionInput>(), Prof)).ThrowsAsync(new ArgumentException("Marque a alternativa correta."));
        Assert.IsType<BadRequestObjectResult>(await Controller().AddQuestion(7, Mc()));
    }

    [Fact]
    public async Task AddQuestion_Unexpected_Returns500()
    {
        _service.Setup(s => s.AddQuestionAsync(7, It.IsAny<ExamQuestionInput>(), Prof)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Assert.IsType<ObjectResult>(await Controller().AddQuestion(7, Mc())).StatusCode);
    }

    [Fact]
    public async Task GeneratePins_NoStoreAndReturnsPins()
    {
        _service.Setup(s => s.GeneratePinsAsync(5, null, false, false, Prof))
            .ReturnsAsync(new List<ExamPinIssued> { new(3, "A S", "2026001", "a@x", "012345", false) });
        var controller = Controller();
        var ok = Assert.IsType<OkObjectResult>(await controller.GeneratePins(new ExamPinGenerateRequest { CourseId = 5 }));
        Assert.Equal("012345", Assert.Single(Assert.IsType<List<ExamPinIssuedDto>>(ok.Value)).Pin);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Delete_ReturnsNoContent()
        => Assert.IsType<NoContentResult>(await Controller().Delete(7));
}
