using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Export;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Provas (graded exams), professor side: exams, questions, the practice-bank warning, the
/// professor's results view and per-student PINs. Students are served by tutoria-api.
/// Access = same as assignments (super admin; university staff within their university) and the
/// institution must have the Provas module (University.HasExams).
/// </summary>
public class ExamService : IExamService
{
    private readonly IExamRepository _exams;
    private readonly ICourseRepository _courses;
    private readonly IEmailService _email;
    private readonly IAuditLogService _audit;
    private readonly IGradeDeliveryService _gradeDeliveries;
    private readonly IProfessorCourseRepository _professorCourses;
    private readonly IUserRepository _users;
    private readonly ILogger<ExamService> _logger;

    public ExamService(IExamRepository exams, ICourseRepository courses, IEmailService email,
        IAuditLogService audit, IGradeDeliveryService gradeDeliveries, IProfessorCourseRepository professorCourses,
        IUserRepository users, ILogger<ExamService> logger)
    {
        _professorCourses = professorCourses;
        _users = users;
        _exams = exams;
        _courses = courses;
        _email = email;
        _audit = audit;
        _gradeDeliveries = gradeDeliveries;
        _logger = logger;
    }

    // ---------------- exams ----------------

    public async Task<List<ExamListEntry>> ListAsync(int courseId, User currentUser)
    {
        await EnsureCourseAsync(courseId, currentUser);
        var exams = await _exams.GetByCourseAsync(courseId);
        var counts = await _exams.GetAttemptCountsAsync(exams.Select(e => e.Id).ToList());
        var now = DateTime.UtcNow;
        return exams.Select(e =>
        {
            var c = counts.GetValueOrDefault(e.Id);
            return new ExamListEntry(e, c.Attempts, c.Submitted, ExamRules.Status(e, now), c.Approved, c.Released);
        }).ToList();
    }

    public async Task<ExamDetailResult?> GetAsync(int id, User currentUser)
    {
        var exam = await _exams.GetDetailAsync(id);
        if (exam == null) return null;
        await EnsureAccessAsync(exam.Course, currentUser);
        return await DetailAsync(exam);
    }

    public async Task<ExamDetailResult> CreateAsync(int courseId, ExamSettingsInput input, User currentUser)
    {
        var course = await EnsureCourseAsync(courseId, currentUser);
        var exam = new Exam
        {
            CourseId = courseId,
            Title = "",
            CreatedByUserId = currentUser.UserId,
        };
        ApplySettings(exam, course, input, hasOpenQuestions: false, locked: false);
        await _exams.AddAsync(exam);
        await LogAsync(currentUser, course.UniversityId, "Create", exam);
        var created = await _exams.GetDetailAsync(exam.Id) ?? exam;
        return await DetailAsync(created);
    }

    public async Task<ExamDetailResult> UpdateAsync(int id, ExamSettingsInput input, User currentUser)
    {
        var exam = await LoadAsync(id, currentUser);
        var locked = await _exams.HasAttemptsAsync(id);
        ApplySettings(exam, exam.Course, input, HasOpen(exam), locked);
        if (exam.IsVisible) ValidatePublishable(exam);
        await _exams.UpdateAsync(exam);
        await LogAsync(currentUser, exam.Course.UniversityId, "Update", exam);
        return await DetailAsync(exam);
    }

    public async Task DeleteAsync(int id, User currentUser)
    {
        var exam = await LoadAsync(id, currentUser);
        exam.DeletedAt = DateTime.UtcNow;
        exam.IsVisible = false;
        exam.IsOpen = false;
        await _exams.UpdateAsync(exam);
        await LogAsync(currentUser, exam.Course.UniversityId, "Delete", exam);
    }

    public async Task<ExamDetailResult> SetVisibilityAsync(int id, bool isVisible, User currentUser)
    {
        var exam = await LoadAsync(id, currentUser);
        if (isVisible) ValidatePublishable(exam);
        var old = exam.IsVisible;
        exam.IsVisible = isVisible;
        await _exams.UpdateAsync(exam);
        await LogAsync(currentUser, exam.Course.UniversityId, "Update", exam,
            new() { ["IsVisible"] = (old, isVisible) });
        return await DetailAsync(exam);
    }

    public async Task<ExamDetailResult> SetOpenAsync(int id, bool isOpen, User currentUser)
    {
        var exam = await LoadAsync(id, currentUser);
        if (exam.AvailabilityMode != ExamRules.ModeManual)
            throw new ArgumentException("Abrir e fechar à mão só vale para provas no modo manual.");
        if (isOpen && exam.Questions.Count == 0)
            throw new ArgumentException("Adicione ao menos uma questão antes de abrir a prova.");
        var old = exam.IsOpen;
        exam.IsOpen = isOpen;
        // Closing an exam that was open = "Encerrada"; opening it again clears that.
        if (isOpen) exam.ClosedAt = null;
        else if (old) exam.ClosedAt = DateTime.UtcNow;
        await _exams.UpdateAsync(exam);
        await LogAsync(currentUser, exam.Course.UniversityId, "Update", exam,
            new() { ["IsOpen"] = (old, isOpen) });
        return await DetailAsync(exam);
    }

    // ---------------- questions ----------------

    public async Task<ExamQuestion> AddQuestionAsync(int examId, ExamQuestionInput input, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        await EnsureUnlockedAsync(examId);
        var question = new ExamQuestion { ExamId = examId, Type = "", Text = "" };
        ApplyQuestion(question, input);
        EnsureAttemptsStillValid(exam, question);
        question.BankMatchQuizId = await CheckBankAsync(exam.CourseId, question.Text, input.AcknowledgeBankMatch);
        question.Position = exam.Questions.Count == 0 ? 1 : exam.Questions.Max(q => q.Position) + 1;
        var added = await _exams.AddQuestionAsync(question);
        await AuditQuestionAsync(currentUser, exam, "AddExamQuestion", added, new()
        {
            ["Type"] = (null, added.Type), ["Points"] = (null, added.Points), ["BankMatchQuizId"] = (null, added.BankMatchQuizId),
        });
        return added;
    }

    public async Task<ExamQuestion> UpdateQuestionAsync(int examId, int questionId, ExamQuestionInput input, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        await EnsureUnlockedAsync(examId);
        var question = exam.Questions.FirstOrDefault(q => q.Id == questionId)
            ?? throw new KeyNotFoundException("Questão não encontrada");
        var oldText = question.Text;
        var before = (question.Type, question.Points, question.CorrectOptionIndex);
        ApplyQuestion(question, input);
        EnsureAttemptsStillValid(exam, question);
        // Only a changed statement is checked again: an unchanged one was already accepted.
        if (ExamRules.Normalize(oldText) != ExamRules.Normalize(question.Text))
            question.BankMatchQuizId = await CheckBankAsync(exam.CourseId, question.Text, input.AcknowledgeBankMatch);
        question.UpdatedAt = DateTime.UtcNow;
        await _exams.SaveChangesAsync();
        await AuditQuestionAsync(currentUser, exam, "UpdateExamQuestion", question, new()
        {
            ["TextChanged"] = (null, ExamRules.Normalize(oldText) != ExamRules.Normalize(question.Text)),
            ["Type"] = (before.Type, question.Type),
            ["Points"] = (before.Points, question.Points),
            ["CorrectOptionIndex"] = (before.CorrectOptionIndex, question.CorrectOptionIndex),
        });
        return question;
    }

    public async Task DeleteQuestionAsync(int examId, int questionId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        await EnsureUnlockedAsync(examId);
        var question = exam.Questions.FirstOrDefault(q => q.Id == questionId)
            ?? throw new KeyNotFoundException("Questão não encontrada");
        await _exams.RemoveQuestionAsync(question);
        exam.Questions.Remove(question);
        var pos = 1;
        foreach (var q in exam.Questions.OrderBy(q => q.Position)) q.Position = pos++;
        if (exam.Questions.Count == 0) { exam.IsVisible = false; exam.IsOpen = false; }
        await _exams.SaveChangesAsync();
        await AuditQuestionAsync(currentUser, exam, "DeleteExamQuestion", question, new()
        {
            ["Type"] = (question.Type, null), ["Points"] = (question.Points, null),
        });
    }

    /// <summary>Traceability of what students are graded on (who changed which question, when).</summary>
    private Task AuditQuestionAsync(User currentUser, Exam exam, string action, ExamQuestion q,
        Dictionary<string, (object?, object?)> changes)
    {
        changes["ExamId"] = (null, exam.Id);
        return _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, action,
            "ExamQuestion", q.Id, exam.Title, changes);
    }

    public async Task<List<ExamQuestion>> ReorderQuestionsAsync(int examId, List<int> questionIds, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        await EnsureUnlockedAsync(examId);
        var current = exam.Questions.Select(q => q.Id).OrderBy(i => i).ToList();
        if (questionIds.Count != current.Count || !questionIds.OrderBy(i => i).SequenceEqual(current))
            throw new ArgumentException("A nova ordem precisa ter todas as questões da prova, uma vez cada.");
        for (var i = 0; i < questionIds.Count; i++)
            exam.Questions.First(q => q.Id == questionIds[i]).Position = i + 1;
        await _exams.SaveChangesAsync();
        return exam.Questions.OrderBy(q => q.Position).ToList();
    }

    public async Task<List<ExamQuestion>> ImportFromBankAsync(int examId, List<int> quizIds, decimal? points,
        bool acknowledgeBankMatch, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        await EnsureUnlockedAsync(examId);
        if (quizIds.Count == 0) throw new ArgumentException("Escolha ao menos uma questão do banco.");
        if (quizIds.Count > 100) throw new ArgumentException("Importe no máximo 100 questões por vez.");
        var bank = (await _exams.GetBankQuizzesAsync(exam.CourseId)).ToDictionary(b => b.Id);
        var picked = quizIds.Distinct().Select(id => bank.GetValueOrDefault(id)
            ?? throw new KeyNotFoundException($"Questão {id} não está no banco desta disciplina")).ToList();
        if (!acknowledgeBankMatch)
            throw new ExamBankMatchException(picked[0].Id, picked[0].QuestionText);
        var p = points ?? 1m;
        if (p <= 0 || p > 1000) throw new ArgumentException("A pontuação deve ser maior que zero.");

        var next = exam.Questions.Count == 0 ? 1 : exam.Questions.Max(q => q.Position) + 1;
        var created = new List<ExamQuestion>();
        foreach (var b in picked)
        {
            var options = new List<string> { b.OptionA, b.OptionB, b.OptionC, b.OptionD };
            if (!string.IsNullOrWhiteSpace(b.OptionE)) options.Add(b.OptionE!);
            var correct = char.ToUpperInvariant((b.CorrectAnswer ?? "A").Trim().FirstOrDefault('A')) - 'A';
            if (correct < 0 || correct >= options.Count) correct = 0;
            created.Add(new ExamQuestion
            {
                ExamId = examId,
                Position = next++,
                Type = ExamRules.TypeMultipleChoice,
                Text = b.QuestionText,
                Points = p,
                OptionsJson = JsonSerializer.Serialize(options),
                CorrectOptionIndex = correct,
                SourceQuizId = b.Id,
                BankMatchQuizId = b.Id,
            });
        }
        await _exams.AddQuestionsAsync(created);
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "ImportExamQuestionsFromBank",
            "Exam", exam.Id, exam.Title, new()
            {
                ["QuizIds"] = (null, string.Join(",", quizIds)),
                ["Imported"] = (null, created.Count),
            });
        return created;
    }

    // ---------------- results ----------------

    public async Task<List<ExamAttemptRow>> GetAttemptsAsync(int examId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempts = await _exams.GetAttemptsWithStudentAsync(examId);
        var events = await _exams.GetIntegrityEventsAsync(attempts.Select(a => a.Id).ToList());
        var byAttempt = events.GroupBy(e => e.AttemptId).ToDictionary(g => g.Key, g => g.ToList());
        var matriculas = await _exams.GetMatriculasAsync(exam.Course.UniversityId,
            attempts.Select(a => a.StudentId).Distinct().ToList());
        var now = DateTime.UtcNow;
        return attempts.Select(a =>
        {
            var summary = IntegritySummary.From(byAttempt.GetValueOrDefault(a.Id) ?? new());
            var name = a.Student == null ? $"#{a.StudentId}" : $"{a.Student.FirstName} {a.Student.LastName}".Trim();
            return new ExamAttemptRow(a, name, matriculas.GetValueOrDefault(a.StudentId),
                new IntegritySummaryView(summary, ExamRules.IsFlagged(summary)),
                ExamRules.EffectiveAttemptStatus(a, now));
        }).ToList();
    }

    public async Task<Dictionary<int, ExamReviewProgress>> GetReviewProgressAsync(Exam exam, IReadOnlyCollection<ExamAttempt> attempts)
    {
        var reviewed = await _exams.GetReviewedCountsAsync(attempts.Select(a => a.Id).ToList());
        return attempts.ToDictionary(a => a.Id,
            a => new ExamReviewProgress(Math.Min(reviewed.GetValueOrDefault(a.Id), QuestionsOf(exam, a).Count),
                QuestionsOf(exam, a).Count));
    }

    // ---------------- human review ----------------
    // The professor checks every answer ("Conferida", with the points they give), then confirms the
    // correction (approve) and releases the grade to the student. The assistant (tutoria-api) only
    // drafts help for open answers; nothing is graded or approved automatically, nothing in bulk
    // (Resolução CNE/CP 1/2026 Art. 40 §4).

    public async Task<ExamAttemptReview> GetAttemptReviewAsync(int examId, int attemptId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempt = await _exams.GetAttemptForReviewAsync(examId, attemptId)
            ?? throw new KeyNotFoundException("Tentativa não encontrada");
        return await ReviewAsync(exam, attempt, currentUser);
    }

    public async Task<ExamReviewItem> ReviewAnswerAsync(int examId, int attemptId, int questionId, decimal? points,
        string? comment, bool reviewed, User currentUser, bool answerRead = false)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempt = await LoadReviewableAsync(exam, attemptId);
        if (attempt.ReviewStatus == ExamRules.ReviewApproved)
            throw new ExamReviewException("attempt_approved", "A correção desta tentativa já foi confirmada. Reabra a correção para alterar.");
        var question = QuestionsOf(exam, attempt).FirstOrDefault(q => q.Id == questionId)
            ?? throw new KeyNotFoundException("Questão não encontrada nesta tentativa");
        if (points != null && (points < 0 || points > question.Points))
            throw new ArgumentException($"A nota desta questão vai de 0 a {question.Points:0.##}.");
        if (reviewed && points == null)
            throw new ArgumentException("Informe a nota antes de marcar a questão como conferida.");
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > 4000 }) throw new ArgumentException("O comentário pode ter no máximo 4000 caracteres.");

        var now = DateTime.UtcNow;
        var answer = attempt.Answers.FirstOrDefault(a => a.QuestionId == questionId);
        if (answer == null)
        {
            // Left blank: the review still needs a row to keep the professor's points and check.
            answer = new ExamAnswer
            {
                AttemptId = attempt.Id,
                QuestionId = questionId,
                AnsweredAt = attempt.SubmittedAt ?? now,
                CreatedAt = now,
            };
            attempt.Answers.Add(answer);
            _exams.AddAnswer(answer);
        }
        // Each reviewer reads for themselves: a second professor marks it read again.
        if (answerRead && answer.AnswerReadByUserId != currentUser.UserId)
        {
            answer.AnswerReadAt = now;
            answer.AnswerReadByUserId = currentUser.UserId;
        }
        // MEC institution, any mode: an open answer is confirmed only by someone who read it whole
        // (CNE/CP 1/2026 Art. 40 §4) — the assistant is never a shortcut.
        // A blank answer has nothing to read.
        var readRequired = ExamRules.ReadRequired(exam.Course.University, question)
            && !string.IsNullOrWhiteSpace(answer.TextAnswer);
        if (reviewed && readRequired && answer.AnswerReadByUserId != currentUser.UserId)
            throw new ExamReviewException("read_first", "Confirme que leu a resposta inteira antes de marcar como conferida.");

        var before = (answer.ReviewedPoints, Reviewed: answer.ReviewedAt != null);

        answer.ReviewedPoints = points == null ? null : Math.Round(points.Value, 2);
        answer.ReviewerComment = comment;
        answer.ReviewedAt = reviewed ? now : null;
        answer.ReviewedByUserId = reviewed ? currentUser.UserId : null;
        answer.SuggestionDecision = reviewed && answer.SuggestedPoints != null && answer.ReviewedPoints != null
            ? (answer.ReviewedPoints == answer.SuggestedPoints ? ExamRules.SuggestionAccepted : ExamRules.SuggestionChanged)
            : null;
        answer.UpdatedAt = now;
        await _exams.SaveChangesAsync();
        // Traceability: every confirmation (and un-confirmation) of an answer, with points before/after.
        if (reviewed || before.Reviewed)
        {
            await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId,
                reviewed ? "ReviewExamAnswer" : "UnreviewExamAnswer", "ExamAttempt", attempt.Id, exam.Title, new()
                {
                    ["QuestionId"] = (null, questionId),
                    ["Points"] = (before.ReviewedPoints, answer.ReviewedPoints),
                    ["ReadByReviewer"] = (null, answer.AnswerReadByUserId == currentUser.UserId),
                    ["SuggestedPoints"] = (null, answer.SuggestedPoints),
                    ["SuggestionDecision"] = (null, answer.SuggestionDecision),
                });
        }
        return Item(exam, question, answer, currentUser);
    }

    public async Task<ExamAttemptReview> ApproveAttemptAsync(int examId, int attemptId, string? comment, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempt = await LoadReviewableAsync(exam, attemptId);
        if (attempt.ReviewStatus == ExamRules.ReviewApproved)
            throw new ExamReviewException("attempt_approved", "A correção desta tentativa já foi confirmada.");
        var questions = QuestionsOf(exam, attempt);
        var answers = attempt.Answers.ToDictionary(a => a.QuestionId);
        var missing = questions.Count(q => !answers.TryGetValue(q.Id, out var a) || a.ReviewedAt == null || a.ReviewedPoints == null);
        if (missing > 0)
            throw new ExamReviewException("review_incomplete",
                missing == 1 ? "Falta conferir 1 questão." : $"Faltam conferir {missing} questões.", missing);
        // MEC institution: every answered open question was read whole before being confirmed
        // (also covers ticks made before the rule applied to this institution).
        var unread = questions.Count(q => ExamRules.ReadRequired(exam.Course.University, q)
            && answers.TryGetValue(q.Id, out var a) && !string.IsNullOrWhiteSpace(a.TextAnswer) && a.AnswerReadAt == null);
        if (unread > 0)
            throw new ExamReviewException("read_first",
                unread == 1 ? "Falta marcar 1 resposta como lida." : $"Faltam marcar {unread} respostas como lidas.", unread);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > 4000 }) throw new ArgumentException("O comentário pode ter no máximo 4000 caracteres.");

        var now = DateTime.UtcNow;
        attempt.ReviewStatus = ExamRules.ReviewApproved;
        attempt.FinalScore = questions.Sum(q => answers[q.Id].ReviewedPoints!.Value);
        attempt.MaxScore = questions.Sum(q => q.Points);
        attempt.ReviewerComment = comment;
        attempt.ApprovedAt = now;
        attempt.ApprovedByUserId = currentUser.UserId;
        attempt.UpdatedAt = now;
        await _exams.SaveChangesAsync();
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "ApproveExamAttempt",
            "ExamAttempt", attempt.Id, exam.Title, new()
            {
                ["StudentId"] = (null, attempt.StudentId),
                ["FinalScore"] = (null, attempt.FinalScore),
                ["MaxScore"] = (null, attempt.MaxScore),
            });
        return await ReviewAsync(exam, attempt, currentUser);
    }

    public async Task<ExamAttemptReview> ReopenAttemptAsync(int examId, int attemptId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempt = await _exams.GetAttemptForReviewAsync(examId, attemptId)
            ?? throw new KeyNotFoundException("Tentativa não encontrada");
        if (attempt.ReviewStatus != ExamRules.ReviewApproved)
            throw new ExamReviewException("attempt_not_approved", "Esta correção ainda não foi confirmada.");
        var wasReleased = attempt.ReleasedAt != null;
        attempt.ReviewStatus = ExamRules.ReviewPending;
        attempt.ApprovedAt = null;
        attempt.ApprovedByUserId = null;
        attempt.ReleasedAt = null;
        attempt.ReleasedByUserId = null;
        attempt.UpdatedAt = DateTime.UtcNow;
        await _exams.SaveChangesAsync();
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "ReopenExamAttempt",
            "ExamAttempt", attempt.Id, exam.Title, new()
            {
                ["StudentId"] = (null, attempt.StudentId),
                ["WasReleased"] = (wasReleased, false),
            });
        if (wasReleased)
        {
            await _gradeDeliveries.EnqueueAsync(exam, new[] { attempt }, GradeDeliveryRules.EventWithdrawn);
        }
        return await ReviewAsync(exam, attempt, currentUser);
    }

    public async Task<int> ReleaseAsync(int examId, List<int>? attemptIds, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempts = await _exams.GetAttemptsWithStudentAsync(examId);
        if (attemptIds != null)
        {
            var wanted = attemptIds.ToHashSet();
            if (wanted.Count == 0) throw new ArgumentException("Escolha ao menos uma tentativa.");
            if (wanted.Any(id => attempts.All(a => a.Id != id)))
                throw new KeyNotFoundException("Tentativa não encontrada nesta prova");
            if (attempts.Any(a => wanted.Contains(a.Id) && a.ReviewStatus != ExamRules.ReviewApproved))
                throw new ExamReviewException("attempt_not_approved", "Só dá para liberar notas de correções confirmadas.");
            attempts = attempts.Where(a => wanted.Contains(a.Id)).ToList();
        }
        // Only corrections the professor confirmed one by one; releasing just publishes them.
        var toRelease = attempts.Where(a => a.ReviewStatus == ExamRules.ReviewApproved && a.ReleasedAt == null).ToList();
        if (toRelease.Count == 0) return 0;
        var now = DateTime.UtcNow;
        foreach (var a in toRelease)
        {
            a.ReleasedAt = now;
            a.ReleasedByUserId = currentUser.UserId;
            a.UpdatedAt = now;
        }
        await _exams.SaveChangesAsync();
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "ReleaseExamGrades",
            "Exam", exam.Id, exam.Title, new()
            {
                ["Released"] = (null, toRelease.Count),
                ["AttemptIds"] = (null, string.Join(",", toRelease.Select(a => a.Id))),
            });
        // The institution's system and the LMS gradebook get them in the background.
        await _gradeDeliveries.EnqueueAsync(exam, toRelease, GradeDeliveryRules.EventReleased);
        return toRelease.Count;
    }

    public async Task<ExamAssistantReport> GetAssistantReportAsync(int examId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var positions = exam.Questions.ToDictionary(q => q.Id, q => q.Position);
        var decided = (await _exams.GetAnswersOfExamAsync(examId))
            .Where(a => a.SuggestedPoints != null && a.ReviewedAt != null && a.ReviewedPoints != null)
            .ToList();
        ExamAssistantReportRow Row(int questionId, List<ExamAnswer> list) => new(
            questionId, positions.GetValueOrDefault(questionId),
            list.Count,
            list.Count(a => a.ReviewedPoints == a.SuggestedPoints),
            list.Count(a => a.ReviewedPoints != a.SuggestedPoints),
            list.Count(a => a.ReviewedPoints > a.SuggestedPoints),
            list.Count(a => a.ReviewedPoints < a.SuggestedPoints),
            list.Count == 0 ? 0 : Math.Round(list.Average(a => Math.Abs(a.ReviewedPoints!.Value - a.SuggestedPoints!.Value)), 2));
        var rows = decided.GroupBy(a => a.QuestionId).Select(g => Row(g.Key, g.ToList()))
            .OrderBy(r => r.Position).ToList();
        var all = Row(0, decided);
        return new ExamAssistantReport(all.Suggestions, all.Accepted, all.Changed, all.Raised, all.Lowered,
            all.AvgAbsDifference, rows);
    }

    public async Task<List<ExamAppealView>> GetAppealsAsync(int examId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var appeals = await _exams.GetAppealsAsync(examId);
        var matriculas = await _exams.GetMatriculasAsync(exam.Course.UniversityId,
            appeals.Select(a => a.StudentId).Distinct().ToList());
        return appeals.Select(a => ToAppealView(exam, a, matriculas.GetValueOrDefault(a.StudentId))).ToList();
    }

    public async Task<ExamAppealView> RespondAppealAsync(int examId, int appealId, string response, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        response = (response ?? "").Trim();
        if (response.Length == 0) throw new ArgumentException("Escreva a resposta para o aluno.");
        if (response.Length > 4000) throw new ArgumentException("A resposta pode ter no máximo 4000 caracteres.");
        var appeal = await _exams.GetAppealAsync(examId, appealId)
            ?? throw new KeyNotFoundException("Contestação não encontrada");
        var now = DateTime.UtcNow;
        appeal.Response = response;
        appeal.Status = ExamRules.AppealAnswered;
        appeal.RespondedAt = now;
        appeal.RespondedByUserId = currentUser.UserId;
        await _exams.SaveChangesAsync();
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "RespondExamAppeal",
            "ExamGradeAppeal", appeal.Id, exam.Title, new()
            {
                ["AttemptId"] = (null, appeal.AttemptId),
                ["StudentId"] = (null, appeal.StudentId),
            });
        // Tell the student (contest channel, CNE/CP 1/2026): only that it was answered; they read it in the widget.
        var student = appeal.Attempt?.Student;
        if (!string.IsNullOrWhiteSpace(student?.Email) && student.Email.Contains('@'))
        {
            try
            {
                await _email.SendExamAppealAnsweredEmailAsync(student.Email, $"{student.FirstName} {student.LastName}".Trim(),
                    exam.Title, exam.Course.Name, exam.Course.University?.Name ?? "", student.LanguagePreference ?? "pt-br");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not e-mail the appeal answer notice to student {StudentId}", appeal.StudentId);
            }
        }
        var matricula = (await _exams.GetMatriculasAsync(exam.Course.UniversityId, new[] { appeal.StudentId }))
            .GetValueOrDefault(appeal.StudentId);
        return ToAppealView(exam, appeal, matricula);
    }

    public Task<Dictionary<int, int>> GetOpenAppealCountsAsync(IReadOnlyCollection<int> attemptIds)
        => _exams.GetOpenAppealCountsAsync(attemptIds);

    private static ExamAppealView ToAppealView(Exam exam, ExamGradeAppeal a, string? matricula)
    {
        var student = a.Attempt?.Student;
        var name = student == null ? $"#{a.StudentId}" : $"{student.FirstName} {student.LastName}".Trim();
        int? position = a.QuestionId == null ? null : exam.Questions.FirstOrDefault(q => q.Id == a.QuestionId)?.Position;
        return new ExamAppealView(a, name, matricula, position);
    }

    /// <summary>Questions of an attempt in the exam's own order (so every student is reviewed alike).</summary>
    private static List<ExamQuestion> QuestionsOf(Exam exam, ExamAttempt attempt)
    {
        HashSet<int>? ids = null;
        try
        {
            var order = JsonSerializer.Deserialize<List<int>>(attempt.QuestionOrderJson ?? "[]");
            if (order is { Count: > 0 }) ids = order.ToHashSet();
        }
        catch (JsonException) { }
        return exam.Questions.Where(q => ids == null || ids.Contains(q.Id)).OrderBy(q => q.Position).ToList();
    }

    private async Task<ExamAttempt> LoadReviewableAsync(Exam exam, int attemptId)
    {
        var attempt = await _exams.GetAttemptForReviewAsync(exam.Id, attemptId)
            ?? throw new KeyNotFoundException("Tentativa não encontrada");
        if (ExamRules.EffectiveAttemptStatus(attempt, DateTime.UtcNow) == ExamRules.AttemptInProgress)
            throw new ExamReviewException("attempt_in_progress", "O aluno ainda está fazendo esta prova.");
        return attempt;
    }

    private async Task<ExamAttemptReview> ReviewAsync(Exam exam, ExamAttempt attempt, User currentUser)
    {
        var events = await _exams.GetIntegrityEventsAsync(new[] { attempt.Id });
        var summary = IntegritySummary.From(events);
        var matricula = (await _exams.GetMatriculasAsync(exam.Course.UniversityId, new[] { attempt.StudentId }))
            .GetValueOrDefault(attempt.StudentId);
        var names = await _exams.GetUserNamesAsync(new[] { attempt.ApprovedByUserId, attempt.ReleasedByUserId }
            .Where(i => i != null).Select(i => i!.Value).Distinct().ToList());
        var answers = attempt.Answers.ToDictionary(a => a.QuestionId);
        var items = QuestionsOf(exam, attempt)
            .Select(q => Item(exam, q, answers.GetValueOrDefault(q.Id), currentUser))
            .ToList();
        var name = attempt.Student == null ? $"#{attempt.StudentId}" : $"{attempt.Student.FirstName} {attempt.Student.LastName}".Trim();
        return new ExamAttemptReview(exam, attempt, name, matricula,
            new IntegritySummaryView(summary, ExamRules.IsFlagged(summary)),
            ExamRules.EffectiveAttemptStatus(attempt, DateTime.UtcNow),
            events.OrderBy(e => e.OccurredAt).ToList(), items,
            attempt.ApprovedByUserId is { } ab ? names.GetValueOrDefault(ab) : null,
            attempt.ReleasedByUserId is { } rb ? names.GetValueOrDefault(rb) : null);
    }

    private static ExamReviewItem Item(Exam exam, ExamQuestion q, ExamAnswer? a, User currentUser)
        => new(q, a, ExamRules.ReadRequired(exam.Course.University, q),
            a?.AnswerReadByUserId != null && a.AnswerReadByUserId == currentUser.UserId);

    // ---------------- PINs ----------------

    public async Task<List<ExamPinRosterEntry>> GetPinRosterAsync(int courseId, User currentUser)
    {
        var course = await EnsureCourseAsync(courseId, currentUser);
        var roster = await _exams.GetRosterAsync(courseId, course.UniversityId);
        var pins = (await _exams.GetPinsAsync(course.UniversityId, roster.Select(r => r.StudentId).ToList()))
            .ToDictionary(p => p.UserId);
        var now = DateTime.UtcNow;
        return roster.Select(r =>
        {
            var pin = pins.GetValueOrDefault(r.StudentId);
            var locked = pin?.LockedUntil != null && pin.LockedUntil > now ? pin.LockedUntil : null;
            return new ExamPinRosterEntry(r.StudentId, r.Name, r.Matricula, r.Email, pin != null, pin?.IssuedAt, locked);
        }).ToList();
    }

    public async Task<List<ExamPinIssued>> GeneratePinsAsync(int courseId, List<int>? studentIds, bool regenerate,
        bool sendEmail, User currentUser)
    {
        var course = await EnsureCourseAsync(courseId, currentUser);
        var roster = await _exams.GetRosterAsync(courseId, course.UniversityId);
        var targets = studentIds == null
            ? roster
            : roster.Where(r => studentIds.Contains(r.StudentId)).ToList();
        if (studentIds != null && targets.Count != studentIds.Distinct().Count())
            throw new ArgumentException("Algum aluno não está matriculado nesta disciplina.");

        var existing = (await _exams.GetPinsAsync(course.UniversityId, targets.Select(t => t.StudentId).ToList()))
            .ToDictionary(p => p.UserId);
        var now = DateTime.UtcNow;
        var issued = new List<(ExamRosterRow Row, string Pin)>();
        var changed = new List<StudentExamPin>();
        foreach (var t in targets)
        {
            var pinRow = existing.GetValueOrDefault(t.StudentId);
            if (pinRow != null && !regenerate) continue;
            var pin = NewPin();
            pinRow ??= new StudentExamPin { UserId = t.StudentId, UniversityId = course.UniversityId, PinHash = "" };
            pinRow.PinHash = BCrypt.Net.BCrypt.HashPassword(pin);
            pinRow.IssuedAt = now;
            pinRow.IssuedByUserId = currentUser.UserId;
            pinRow.FailedAttempts = 0;
            pinRow.LockedUntil = null;
            changed.Add(pinRow);
            issued.Add((t, pin));
        }
        if (changed.Count > 0) await _exams.UpsertPinsAsync(changed);

        var result = new List<ExamPinIssued>();
        foreach (var (row, pin) in issued)
        {
            var emailed = false;
            if (sendEmail && !string.IsNullOrWhiteSpace(row.Email))
            {
                try
                {
                    await _email.SendExamPinEmailAsync(row.Email!, row.Name, pin, course.Name,
                        course.University?.Name ?? "", row.LanguagePreference);
                    emailed = true;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not e-mail the exam PIN to student {StudentId}", row.StudentId);
                }
            }
            result.Add(new ExamPinIssued(row.StudentId, row.Name, row.Matricula, row.Email, pin, emailed));
        }

        if (result.Count > 0)
            await _audit.LogAsync(currentUser.UserId, currentUser.Username, course.UniversityId, "GenerateExamPins",
                "Course", course.Id, course.Name, new()
                {
                    ["PinsIssued"] = (null, result.Count),
                    ["Regenerate"] = (null, regenerate),
                    ["Emailed"] = (null, result.Count(r => r.Emailed)),
                });
        return result;
    }

    public async Task UnlockPinAsync(int courseId, int studentId, User currentUser)
    {
        var course = await EnsureCourseAsync(courseId, currentUser);
        var roster = await _exams.GetRosterAsync(courseId, course.UniversityId);
        if (roster.All(r => r.StudentId != studentId))
            throw new KeyNotFoundException("Aluno não está matriculado nesta disciplina");
        var pin = await _exams.GetPinAsync(course.UniversityId, studentId)
            ?? throw new KeyNotFoundException("Este aluno ainda não tem PIN");
        pin.FailedAttempts = 0;
        pin.LockedUntil = null;
        await _exams.UpsertPinsAsync(new[] { pin });
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, course.UniversityId, "UnlockExamPin",
            "User", studentId, null, new() { ["CourseId"] = (null, courseId) });
    }

    // ---------------- helpers ----------------

    /// <summary>6 random digits from a CSPRNG (leading zeros allowed).</summary>
    public static string NewPin()
        => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private async Task<Course> EnsureCourseAsync(int courseId, User currentUser)
    {
        var course = await _courses.GetWithDetailsAsync(courseId)
            ?? throw new KeyNotFoundException($"Course {courseId} not found");
        await EnsureAccessAsync(course, currentUser);
        return course;
    }

    /// <summary>
    /// Super admins: any course. Managers, tutors and coordinators: their institution. Professors:
    /// only courses they are assigned to (unless institution admin) — Provas carry academic weight.
    /// </summary>
    private async Task EnsureAccessAsync(Course course, User currentUser)
    {
        if (currentUser.UserType != UserTypes.SuperAdmin)
        {
            if (currentUser.UserType is not (UserTypes.Manager or UserTypes.Tutor
                or UserTypes.PlatformCoordinator or UserTypes.Professor))
                throw new UnauthorizedAccessException("Access denied");
            if (course.UniversityId != currentUser.UniversityId)
                throw new UnauthorizedAccessException("Access denied: course belongs to a different university");
            if (currentUser.UserType == UserTypes.Professor
                && !await _professorCourses.IsProfessorAssignedToCourseAsync(currentUser.UserId, course.Id))
            {
                // The DB decides institution admin (a token can outlive a demotion).
                var me = await _users.GetByIdAsync(currentUser.UserId);
                if (me?.IsAdmin != true || me.UniversityId != course.UniversityId)
                    throw new UnauthorizedAccessException("Access denied: professor not assigned to this course");
            }
        }
        if (course.University is not { HasExams: true })
            throw new ExamsNotContractedException();
    }

    // ---------------- phase 3: exports + grade deliveries ----------------

    public async Task<ExamGradebook> GetGradebookAsync(int examId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var attempts = await _exams.GetAttemptsWithStudentAsync(examId);
        var answers = await _exams.GetAnswersOfExamAsync(examId);
        var events = await _exams.GetIntegrityEventsAsync(attempts.Select(a => a.Id).ToList());
        var flagged = events.GroupBy(e => e.AttemptId)
            .ToDictionary(g => g.Key, g => ExamRules.IsFlagged(IntegritySummary.From(g.ToList())));
        var matriculas = await _exams.GetMatriculasAsync(exam.Course.UniversityId,
            attempts.Select(a => a.StudentId).Distinct().ToList());
        var questions = exam.Questions.OrderBy(q => q.Position).ToList();
        var examMax = questions.Sum(q => q.Points);
        var byAttempt = answers.GroupBy(a => a.AttemptId).ToDictionary(g => g.Key, g => g.ToList());
        var now = DateTime.UtcNow;

        var rows = attempts.Select(a =>
        {
            var mine = byAttempt.GetValueOrDefault(a.Id) ?? new();
            var confirmed = a.ReviewStatus == ExamRules.ReviewApproved;
            // Only points a person confirmed (the answer ticked "Conferida", or the whole correction
            // confirmed): a draft can hold an assistant's suggestion nobody has checked yet
            // (CNE/CP 1/2026 Art. 40 §4). Multiple choice keeps its answer-key points.
            var points = questions.ToDictionary(q => q.Id,
                q => mine.FirstOrDefault(x => x.QuestionId == q.Id) is not { } ans ? null
                    : ans.ReviewedAt != null || confirmed ? ans.ReviewedPoints ?? ans.AutoPoints
                    : q.Type == ExamRules.TypeOpen ? null : ans.AutoPoints);
            var max = a.MaxScore ?? examMax;
            var score = a.ReviewStatus == ExamRules.ReviewApproved ? a.FinalScore : null;
            return new ExamGradebookRow(
                a.StudentId,
                a.Student == null ? $"#{a.StudentId}" : $"{a.Student.FirstName} {a.Student.LastName}".Trim(),
                matriculas.GetValueOrDefault(a.StudentId), a.Id, a.AttemptNumber,
                ExamRules.EffectiveAttemptStatus(a, now), a.ReviewStatus, a.SubmittedAt, score, max,
                score != null && max > 0 ? Math.Round(score.Value / max * 100, 1) : null,
                a.ReleasedAt, flagged.GetValueOrDefault(a.Id), points);
        }).ToList();

        return new ExamGradebook(exam.Id, exam.Course.UniversityId, exam.Title, exam.Course.Name, exam.Course.Code, examMax,
            questions.Select(q => new ExamGradebookQuestion(q.Id, q.Position, q.Type, q.Points)).ToList(), rows);
    }

    public async Task<ExamExportFile> ExportAsync(int examId, string format, User currentUser)
    {
        format = (format ?? "").Trim().ToLowerInvariant();
        if (format is not ("csv" or "xlsx")) throw new ArgumentException("Formato inválido (use csv ou xlsx).");
        var book = await GetGradebookAsync(examId, currentUser);
        var header = ExamExport.Header(book);
        var rows = book.Rows.Select(r => ExamExport.Row(book, r)).ToList();
        var name = ExamExport.FileName(book, format);
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, book.UniversityId, "ExportExamGrades", "Exam", book.ExamId,
            book.Title, new() { ["Format"] = (null, format), ["Rows"] = (null, rows.Count) });
        return format == "csv"
            ? new ExamExportFile(ExamExport.Csv(header, rows), "text/csv; charset=utf-8", name)
            : new ExamExportFile(SimpleXlsxWriter.Write("Notas", header, rows),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    public async Task<GradeDeliveryOverview> GetGradeDeliveriesAsync(int examId, User currentUser)
        => await _gradeDeliveries.GetOverviewAsync(await LoadAsync(examId, currentUser));

    public async Task<int> RetryGradeDeliveriesAsync(int examId, User currentUser)
    {
        var exam = await LoadAsync(examId, currentUser);
        var count = await _gradeDeliveries.RetryFailedAsync(exam.Id);
        if (count > 0)
        {
            await _audit.LogAsync(currentUser.UserId, currentUser.Username, exam.Course.UniversityId, "RetryExamGradeDeliveries",
                "Exam", exam.Id, exam.Title, new() { ["Requeued"] = (null, count) });
        }
        return count;
    }

    private async Task<Exam> LoadAsync(int id, User currentUser)
    {
        var exam = await _exams.GetDetailAsync(id) ?? throw new KeyNotFoundException("Prova não encontrada");
        await EnsureAccessAsync(exam.Course, currentUser);
        return exam;
    }

    private async Task EnsureUnlockedAsync(int examId)
    {
        if (await _exams.HasAttemptsAsync(examId)) throw new ExamLockedException();
    }

    private async Task<ExamDetailResult> DetailAsync(Exam exam)
    {
        var counts = (await _exams.GetAttemptCountsAsync(new[] { exam.Id })).GetValueOrDefault(exam.Id);
        var texts = new Dictionary<int, string>();
        var matchIds = exam.Questions.Where(q => q.BankMatchQuizId != null).Select(q => q.BankMatchQuizId!.Value).ToHashSet();
        if (matchIds.Count > 0)
        {
            foreach (var b in await _exams.GetBankQuizzesAsync(exam.CourseId))
                if (matchIds.Contains(b.Id)) texts[b.Id] = b.QuestionText;
        }
        return new ExamDetailResult(exam, counts.Attempts, counts.Submitted, ExamRules.Status(exam, DateTime.UtcNow), texts,
            counts.Approved, counts.Released);
    }

    private static bool HasOpen(Exam exam) => exam.Questions.Any(q => q.Type == ExamRules.TypeOpen);

    private static void ApplySettings(Exam exam, Course course, ExamSettingsInput input, bool hasOpenQuestions, bool locked)
    {
        var title = (input.Title ?? "").Trim();
        if (title.Length == 0) throw new ArgumentException("Dê um título para a prova.");
        if (title.Length > 200) throw new ArgumentException("O título pode ter no máximo 200 caracteres.");
        if (!ExamRules.Modes.Contains(input.AvailabilityMode))
            throw new ArgumentException("Modo de disponibilidade inválido.");
        if (input.ModuleId != null && course.Modules.All(m => m.Id != input.ModuleId))
            throw new ArgumentException("O módulo escolhido não pertence a esta disciplina.");
        if (input.TimeLimitMinutes is < 1 or > ExamRules.MaxTimeLimitMinutes)
            throw new ArgumentException($"O tempo máximo deve ficar entre 1 e {ExamRules.MaxTimeLimitMinutes} minutos.");
        if (input.MaxAttempts < 1 || input.MaxAttempts > ExamRules.MaxAttemptsLimit)
            throw new ArgumentException($"O número de tentativas deve ficar entre 1 e {ExamRules.MaxAttemptsLimit}.");
        if (input.MaxAttempts > 1 && hasOpenQuestions)
            throw new ArgumentException("Mais de uma tentativa só em provas só de múltipla escolha.");

        DateTime? opens = input.OpensAt == null ? null : Utc(input.OpensAt.Value);
        DateTime? closes = input.ClosesAt == null ? null : Utc(input.ClosesAt.Value);
        if (opens != null && closes != null && closes <= opens)
            throw new ArgumentException("O fechamento precisa ser depois da abertura.");
        if (input.AvailabilityMode == ExamRules.ModeSchedule && (opens == null) != (closes == null))
            throw new ArgumentException("Na prova agendada, informe a abertura e o fechamento.");

        if (locked && (input.MaxAttempts != exam.MaxAttempts
                       || input.ShuffleQuestions != exam.ShuffleQuestions
                       || input.ShuffleOptions != exam.ShuffleOptions))
            throw new ExamLockedException();

        exam.ModuleId = input.ModuleId;
        exam.Title = title;
        exam.Instructions = string.IsNullOrWhiteSpace(input.Instructions) ? null : input.Instructions.Trim();
        if (exam.AvailabilityMode != input.AvailabilityMode) { exam.IsOpen = false; exam.ClosedAt = null; }
        exam.AvailabilityMode = input.AvailabilityMode;
        exam.OpensAt = opens;
        exam.ClosesAt = closes;
        exam.TimeLimitMinutes = input.TimeLimitMinutes;
        exam.MaxAttempts = input.MaxAttempts;
        exam.ShuffleQuestions = input.ShuffleQuestions;
        exam.ShuffleOptions = input.ShuffleOptions;
    }

    private static void ValidatePublishable(Exam exam)
    {
        if (exam.Questions.Count == 0)
            throw new ArgumentException("Adicione ao menos uma questão antes de mostrar a prova aos alunos.");
        if (exam.AvailabilityMode == ExamRules.ModeSchedule && (exam.OpensAt == null || exam.ClosesAt == null))
            throw new ArgumentException("Na prova agendada, informe a abertura e o fechamento antes de mostrar aos alunos.");
    }

    private static void ApplyQuestion(ExamQuestion q, ExamQuestionInput input)
    {
        if (!ExamRules.QuestionTypes.Contains(input.Type)) throw new ArgumentException("Tipo de questão inválido.");
        var text = (input.Text ?? "").Trim();
        if (text.Length == 0) throw new ArgumentException("Escreva o enunciado da questão.");
        if (text.Length > 20000) throw new ArgumentException("O enunciado é longo demais.");
        if (input.Points <= 0 || input.Points > 1000) throw new ArgumentException("A pontuação deve ser maior que zero.");

        q.Type = input.Type;
        q.Text = text;
        q.Points = Math.Round(input.Points, 2);
        if (input.Type == ExamRules.TypeMultipleChoice)
        {
            var options = (input.Options ?? new()).Select(o => (o ?? "").Trim()).ToList();
            if (options.Count < ExamRules.MinOptions || options.Count > ExamRules.MaxOptions)
                throw new ArgumentException($"A questão de múltipla escolha precisa de {ExamRules.MinOptions} a {ExamRules.MaxOptions} alternativas.");
            if (options.Any(o => o.Length == 0)) throw new ArgumentException("Nenhuma alternativa pode ficar em branco.");
            if (input.CorrectOptionIndex is not { } correct || correct < 0 || correct >= options.Count)
                throw new ArgumentException("Marque a alternativa correta.");
            q.OptionsJson = JsonSerializer.Serialize(options);
            q.CorrectOptionIndex = correct;
            q.ExpectedAnswer = null;
        }
        else
        {
            q.OptionsJson = null;
            q.CorrectOptionIndex = null;
            q.ExpectedAnswer = string.IsNullOrWhiteSpace(input.ExpectedAnswer) ? null : input.ExpectedAnswer.Trim();
        }
    }

    private static void EnsureAttemptsStillValid(Exam exam, ExamQuestion changed)
    {
        if (exam.MaxAttempts > 1 && changed.Type == ExamRules.TypeOpen)
            throw new ArgumentException("Esta prova permite mais de uma tentativa, então só aceita múltipla escolha. Volte para 1 tentativa para adicionar questões abertas.");
    }

    /// <summary>Returns the matching bank question id (acknowledged) or null; throws when not acknowledged.</summary>
    private async Task<int?> CheckBankAsync(int courseId, string text, bool acknowledged)
    {
        var bank = await _exams.GetBankQuizzesAsync(courseId);
        var match = bank.FirstOrDefault(b => ExamRules.IsSimilar(text, b.QuestionText));
        if (match == null) return null;
        if (!acknowledged) throw new ExamBankMatchException(match.Id, match.QuestionText);
        return match.Id;
    }

    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private Task LogAsync(User user, int universityId, string action, Exam exam,
        Dictionary<string, (object? OldValue, object? NewValue)>? changes = null)
        => _audit.LogAsync(user.UserId, user.Username, universityId, action, "Exam", exam.Id, exam.Title, changes);
}
