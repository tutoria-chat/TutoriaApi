using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>Pricing v3 usage alerts and the monthly report (UsageService).</summary>
public partial class ResendEmailService
{
    public async Task SendUsageAlertEmailAsync(string toEmail, string toName, UsageEmail e, string languageCode = "pt-br")
    {
        if (string.IsNullOrWhiteSpace(toEmail))
            throw new ArgumentException("Email address cannot be null or empty.", nameof(toEmail));
        if (!_isEnabled)
        {
            _logger.LogWarning("Email service is disabled. Skipping usage alert {Code} to {Email}", e.Code, toEmail);
            return;
        }

        var lang = (languageCode ?? "pt-br").ToLowerInvariant();
        var culture = CultureInfo.GetCultureInfo(lang switch { "en" => "en-US", "es" => "es-ES", _ => "pt-BR" });
        string N(int? v) => (v ?? 0).ToString("N0", culture);
        string D(DateOnly? d) => d?.ToString(lang == "en" ? "MMM d, yyyy" : "dd/MM/yyyy", culture) ?? "";
        string M(DateOnly? d) => d?.ToString("MMMM yyyy", culture) ?? "";
        var uni = WebUtility.HtmlEncode(e.UniversityName);
        var name = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(toName) ? (lang == "en" ? "there" : lang == "es" ? "" : "") : toName);
        var hello = lang switch
        {
            "en" => $"Hi{(string.IsNullOrEmpty(name) ? "" : " " + name)}!",
            "es" => $"¡Hola{(string.IsNullOrEmpty(name) ? "" : ", " + name)}!",
            _ => $"Olá{(string.IsNullOrEmpty(name) ? "" : ", " + name)}!",
        };
        var url = e.ForTutoria ? $"{_frontendUrl}/universities/{e.UniversityId}/edit?section=grading" : $"{_frontendUrl}/subscription";

        string projection = e.RunsOutAfterEnd || e.RunOutDate == null
            ? lang switch
            {
                "en" => "At the current pace, they do not run out before the contract ends.",
                "es" => "Al ritmo actual, no se agotan antes del fin del contrato.",
                _ => "No ritmo atual, elas não acabam antes do fim do contrato.",
            }
            : lang switch
            {
                "en" => $"At the current pace, they run out around <strong>{D(e.RunOutDate)}</strong>.",
                "es" => $"Al ritmo actual, se agotan alrededor del <strong>{D(e.RunOutDate)}</strong>.",
                _ => $"No ritmo atual, elas acabam por volta de <strong>{D(e.RunOutDate)}</strong>.",
            };
        var topUp = lang switch
        {
            "en" => "To add corrections, reply to this e-mail or write to servico@tutoria40.com.br. Nothing is charged or added automatically.",
            "es" => "Para agregar correcciones, responde este correo o escribe a servico@tutoria40.com.br. Nada se cobra ni se agrega automáticamente.",
            _ => "Para adicionar correções, responda este e-mail ou escreva para servico@tutoria40.com.br. Nada é cobrado nem adicionado automaticamente.",
        };

        string subject, intro, box;
        switch (e.Code)
        {
            case UsageAlertCodes.CorrectionsLow:
            case UsageAlertCodes.CorrectionsVeryLow:
                subject = lang switch
                {
                    "en" => $"{e.UniversityName}: AI corrections are running low",
                    "es" => $"{e.UniversityName}: las correcciones con IA se están agotando",
                    _ => $"{e.UniversityName}: as correções com IA estão acabando",
                };
                intro = lang switch
                {
                    "en" => $"{hello} <strong>{uni}</strong> has used <strong>{N(e.Used)} of the {N(e.Total)}</strong> AI corrections in the contract. {N(e.Left)} are left.",
                    "es" => $"{hello} <strong>{uni}</strong> usó <strong>{N(e.Used)} de las {N(e.Total)}</strong> correcciones con IA del contrato. Quedan {N(e.Left)}.",
                    _ => $"{hello} A <strong>{uni}</strong> já usou <strong>{N(e.Used)} das {N(e.Total)}</strong> correções com IA do contrato. Restam {N(e.Left)}.",
                };
                box = $"<p style=\"margin:0 0 8px 0;\">{projection}</p><p style=\"margin:0;\">{topUp}</p>";
                break;
            case UsageAlertCodes.CorrectionsEmpty:
                subject = lang switch
                {
                    "en" => $"{e.UniversityName}: the AI corrections are used up",
                    "es" => $"{e.UniversityName}: se agotaron las correcciones con IA",
                    _ => $"{e.UniversityName}: as correções com IA acabaram",
                };
                intro = lang switch
                {
                    "en" => $"{hello} <strong>{uni}</strong> has used all <strong>{N(e.Total)}</strong> AI corrections in the contract.",
                    "es" => $"{hello} <strong>{uni}</strong> usó las <strong>{N(e.Total)}</strong> correcciones con IA del contrato.",
                    _ => $"{hello} A <strong>{uni}</strong> usou todas as <strong>{N(e.Total)}</strong> correções com IA do contrato.",
                };
                box = lang switch
                {
                    "en" => $"<p style=\"margin:0 0 8px 0;\">Tests already started can still be re-analysed; new tests wait for more corrections.</p><p style=\"margin:0;\">{topUp}</p>",
                    "es" => $"<p style=\"margin:0 0 8px 0;\">Las pruebas ya iniciadas se pueden volver a analizar; las nuevas esperan más correcciones.</p><p style=\"margin:0;\">{topUp}</p>",
                    _ => $"<p style=\"margin:0 0 8px 0;\">Provas já iniciadas ainda podem ser reanalisadas; as provas novas esperam novas correções.</p><p style=\"margin:0;\">{topUp}</p>",
                };
                break;
            case UsageAlertCodes.StudentsOverContract:
                subject = lang switch
                {
                    "en" => $"{e.UniversityName}: more students are using the tutor than contracted",
                    "es" => $"{e.UniversityName}: más alumnos usan el tutor de lo contratado",
                    _ => $"{e.UniversityName}: mais alunos usando o tutor do que o contratado",
                };
                intro = lang switch
                {
                    "en" => $"{hello} In {M(e.Month)}, <strong>{N(e.StudentsUsing)} students</strong> of <strong>{uni}</strong> used the tutor. The contract covers {N(e.StudentsContracted)}.",
                    "es" => $"{hello} En {M(e.Month)}, <strong>{N(e.StudentsUsing)} alumnos</strong> de <strong>{uni}</strong> usaron el tutor. El contrato cubre {N(e.StudentsContracted)}.",
                    _ => $"{hello} Em {M(e.Month)}, <strong>{N(e.StudentsUsing)} alunos</strong> da <strong>{uni}</strong> usaram o tutor. O contrato cobre {N(e.StudentsContracted)}.",
                };
                box = lang switch
                {
                    "en" => "<p style=\"margin:0;\">Nobody was blocked. If more students will keep using it, talk to Tutoria about adjusting the contract.</p>",
                    "es" => "<p style=\"margin:0;\">Nadie fue bloqueado. Si más alumnos lo seguirán usando, habla con Tutoria para ajustar el contrato.</p>",
                    _ => "<p style=\"margin:0;\">Ninguém foi bloqueado. Se mais alunos vão continuar usando, fale com a Tutoria para ajustar o contrato.</p>",
                };
                break;
            case UsageAlertCodes.PoolLow:
            case UsageAlertCodes.PoolVeryLow:
            case UsageAlertCodes.PoolFull:
                var full = e.Code == UsageAlertCodes.PoolFull;
                subject = lang switch
                {
                    "en" => full ? $"{e.UniversityName}: this month's tutor messages are used up" : $"{e.UniversityName}: this month's tutor messages are running low",
                    "es" => full ? $"{e.UniversityName}: se agotaron los mensajes del tutor de este mes" : $"{e.UniversityName}: los mensajes del tutor de este mes se están agotando",
                    _ => full ? $"{e.UniversityName}: as mensagens do tutor deste mês acabaram" : $"{e.UniversityName}: as mensagens do tutor deste mês estão acabando",
                };
                intro = lang switch
                {
                    "en" => $"{hello} The students of <strong>{uni}</strong> used <strong>{N(e.PoolUsed)} of the {N(e.PoolSize)}</strong> tutor messages of {M(e.Month)}.",
                    "es" => $"{hello} Los alumnos de <strong>{uni}</strong> usaron <strong>{N(e.PoolUsed)} de los {N(e.PoolSize)}</strong> mensajes del tutor de {M(e.Month)}.",
                    _ => $"{hello} Os alunos da <strong>{uni}</strong> usaram <strong>{N(e.PoolUsed)} das {N(e.PoolSize)}</strong> mensagens do tutor de {M(e.Month)}.",
                };
                box = lang switch
                {
                    "en" => full ? "<p style=\"margin:0;\">The tutor pauses until the 1st of next month, when the messages renew.</p>" : "<p style=\"margin:0;\">The messages are shared by every student and renew on the 1st of each month.</p>",
                    "es" => full ? "<p style=\"margin:0;\">El tutor se pausa hasta el día 1 del próximo mes, cuando los mensajes se renuevan.</p>" : "<p style=\"margin:0;\">Los mensajes son compartidos por todos los alumnos y se renuevan el día 1 de cada mes.</p>",
                    _ => full ? "<p style=\"margin:0;\">O tutor fica pausado até o dia 1º do próximo mês, quando as mensagens renovam.</p>" : "<p style=\"margin:0;\">As mensagens são compartilhadas por todos os alunos e renovam todo dia 1º.</p>",
                };
                break;
            default: // monthly report
                subject = lang switch
                {
                    "en" => $"{e.UniversityName}: tutor usage in {M(e.Month)}",
                    "es" => $"{e.UniversityName}: uso del tutor en {M(e.Month)}",
                    _ => $"{e.UniversityName}: uso do tutor em {M(e.Month)}",
                };
                intro = lang switch
                {
                    "en" => $"{hello} Here is how the students of <strong>{uni}</strong> used the tutor in {M(e.Month)}.",
                    "es" => $"{hello} Así usaron el tutor los alumnos de <strong>{uni}</strong> en {M(e.Month)}.",
                    _ => $"{hello} Veja como os alunos da <strong>{uni}</strong> usaram o tutor em {M(e.Month)}.",
                };
                var lines = new List<string>
                {
                    lang switch
                    {
                        "en" => $"Students who used the tutor: <strong>{N(e.StudentsUsing)}</strong> (contract: {N(e.StudentsContracted)}).",
                        "es" => $"Alumnos que usaron el tutor: <strong>{N(e.StudentsUsing)}</strong> (contrato: {N(e.StudentsContracted)}).",
                        _ => $"Alunos que usaram o tutor: <strong>{N(e.StudentsUsing)}</strong> (contrato: {N(e.StudentsContracted)}).",
                    },
                };
                if (e.PoolSize != null)
                    lines.Add(lang switch
                    {
                        "en" => $"Messages used: <strong>{N(e.PoolUsed)} of {N(e.PoolSize)}</strong>.",
                        "es" => $"Mensajes usados: <strong>{N(e.PoolUsed)} de {N(e.PoolSize)}</strong>.",
                        _ => $"Mensagens usadas: <strong>{N(e.PoolUsed)} de {N(e.PoolSize)}</strong>.",
                    });
                if (e.StudentsAtLimit != null)
                    lines.Add(lang switch
                    {
                        "en" => $"Students who reached the {N(e.MessageLimit)} messages of the month: <strong>{N(e.StudentsAtLimit)}</strong>.",
                        "es" => $"Alumnos que llegaron a los {N(e.MessageLimit)} mensajes del mes: <strong>{N(e.StudentsAtLimit)}</strong>.",
                        _ => $"Alunos que chegaram às {N(e.MessageLimit)} mensagens do mês: <strong>{N(e.StudentsAtLimit)}</strong>.",
                    });
                box = string.Join("", lines.Select(l => $"<p style=\"margin:0 0 8px 0;\">{l}</p>"));
                var names = e.ForTutoria ? null : e.StudentsAtLimitNames;
                if (names is { Count: > 0 })
                {
                    var shown = names.Take(50).Select(WebUtility.HtmlEncode).ToList();
                    var more = names.Count - shown.Count;
                    box += $"<ul style=\"margin:0;padding-left:18px;\">{string.Join("", shown.Select(n => $"<li>{n}</li>"))}</ul>"
                        + (more > 0 ? $"<p style=\"margin:8px 0 0 0;\">+{N(more)}</p>" : "");
                }
                break;
        }

        var cta = lang switch { "en" => "See usage", "es" => "Ver el uso", _ => "Ver o uso" };
        var footer = e.ForTutoria
            ? "Cópia para a equipe Tutoria (sem nomes de alunos)."
            : lang switch
            {
                "en" => "You receive this because you manage the TutorIA subscription of your institution.",
                "es" => "Recibes este aviso porque gestionas la suscripción de TutorIA de tu institución.",
                _ => "Você recebe este aviso porque gerencia a assinatura da TutorIA na sua instituição.",
            };
        var html = LifecycleEmailHtml(intro, box, cta, url, footer);
        var text = $"{StripTags(intro)}\n\n{StripTags(box.Replace("</p>", "\n").Replace("</li>", "\n"))}\n{cta}: {url}\n\n{footer}";
        await SendEmailAsync(toEmail, subject, html, text);
    }
}
