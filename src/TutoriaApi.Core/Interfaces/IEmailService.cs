namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// Service for sending transactional emails via AWS SES.
/// </summary>
public interface IEmailService
{
    /// <summary>
    /// Send password reset email with secure token link.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="username">Username for login (displayed on password setup page)</param>
    /// <param name="resetToken">Password reset token to include in link</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendPasswordResetEmailAsync(string toEmail, string toName, string username, string resetToken, string languageCode = "en");

    /// <summary>
    /// Send welcome email for newly created user account with password setup link.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="username">Username for login</param>
    /// <param name="resetToken">Password reset token for setting up password</param>
    /// <param name="userType">User type (professor, super_admin, student)</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendWelcomeEmailAsync(string toEmail, string toName, string username, string resetToken, string userType, string languageCode = "en");

    /// <summary>
    /// Send account created notification email (without temporary password).
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="username">Username for login</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendAccountCreatedEmailAsync(string toEmail, string toName, string username, string languageCode = "en");

    /// <summary>
    /// Send password changed confirmation email as security notification.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendPasswordChangedConfirmationEmailAsync(string toEmail, string toName, string languageCode = "en");

    /// <summary>
    /// Send two-factor authentication code via email.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="code">MFA code (6 digits)</param>
    /// <param name="expiryMinutes">Code expiry time in minutes</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendTwoFactorCodeEmailAsync(string toEmail, string toName, string code, int expiryMinutes, string languageCode = "en");

    /// <summary>
    /// Send notification email when a user is added to a university by an admin.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="universityName">Name of the university the user was added to</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendUniversityAddedEmailAsync(string toEmail, string toName, string universityName, string languageCode = "en");

    /// <summary>
    /// Send security alert email for suspicious activity.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="alertMessage">Security alert message</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendSecurityAlertEmailAsync(string toEmail, string toName, string alertMessage, string languageCode = "en");

    /// <summary>
    /// Send invitation email for a new user to join a university on the platform.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="universityName">Name of the university (null for super_admin invitations)</param>
    /// <param name="roleName">Role being assigned (e.g., "professor", "super_admin")</param>
    /// <param name="token">Invitation token for accepting the invitation</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    /// <returns>Task representing the async operation</returns>
    Task SendInvitationEmailAsync(string toEmail, string universityName, string roleName, string token, string languageCode = "en");

    /// <summary>
    /// Send an upcoming course-event reminder (test, assignment due date, etc.) to a student.
    /// </summary>
    /// <param name="toEmail">Recipient email address</param>
    /// <param name="toName">Recipient first name for personalization</param>
    /// <param name="eventTitle">Event title (e.g. "Prova 1")</param>
    /// <param name="eventType">test | assignment | holiday | field_event | other</param>
    /// <param name="courseName">Course the event belongs to</param>
    /// <param name="whenLocalFormatted">Event date/time already formatted in the student's locale (America/Sao_Paulo)</param>
    /// <param name="timeUntil">Human description of the remaining time (e.g. "amanhã", "em 7 dias")</param>
    /// <param name="languageCode">Language code for email template (e.g., "en", "pt-br", "es")</param>
    Task SendCourseEventReminderEmailAsync(
        string toEmail, string toName, string eventTitle, string eventType,
        string courseName, string whenLocalFormatted, string timeUntil, string languageCode = "pt-br");

    /// <summary>
    /// The student's personal PIN for Provas (graded exams in the widget). Sent only when the
    /// professor ticks "send by e-mail" while generating PINs; the PIN is never stored in clear.
    /// </summary>
    Task SendExamPinEmailAsync(
        string toEmail, string toName, string pin, string courseName, string universityName, string languageCode = "pt-br");

    /// <summary>
    /// Tells a student the professor answered their contestation of a Provas correction. The reply
    /// itself is not in the e-mail: the student reads it in the Provas tab of the widget.
    /// </summary>
    Task SendExamAppealAnsweredEmailAsync(
        string toEmail, string toName, string examTitle, string courseName, string universityName, string languageCode = "pt-br");

    /// <summary>
    /// Daily alert to an assigned professor: the course has an access key but
    /// no students for 3+ days. Links to the course page (where "course not in
    /// use" stops the alerts).
    /// </summary>
    Task SendCourseUnusedAlertEmailAsync(
        string toEmail, string toName, int courseId, string courseName, string languageCode = "pt-br");

    /// <summary>
    /// Warning to an assigned professor: the course's students will be removed
    /// on <paramref name="removalDateFormatted"/> (7 days from now). Links to the
    /// course page, where removal can be held for 7 more days or paused.
    /// </summary>
    Task SendCourseRemovalWarningEmailAsync(
        string toEmail, string toName, int courseId, string courseName, int studentsCount,
        string removalDateFormatted, string languageCode = "pt-br");

    /// <summary>
    /// Send the student their freshly generated weekly study plan.
    /// </summary>
    /// <param name="bodyHtml">Pre-rendered plan content (overview + days) — already HTML-encoded</param>
    /// <param name="dailyReminderEnabled">Whether the student opted into daily morning reminders</param>
    Task SendStudyPlanEmailAsync(
        string toEmail, string toName, string courseName,
        string bodyHtml, string bodyText, bool dailyReminderEnabled, string languageCode = "pt-br");

    /// <summary>
    /// Send the morning reminder with today's tasks from the student's study plan.
    /// </summary>
    Task SendStudyPlanDailyReminderEmailAsync(
        string toEmail, string toName, string courseName,
        string dayTitle, string tasksHtml, string tasksText, string languageCode = "pt-br");

    /// <summary>
    /// Nudge a student whose daily study streak is about to break.
    /// </summary>
    Task SendStreakSaverEmailAsync(
        string toEmail, string toName, int streakDays, string languageCode = "pt-br");

    /// <summary>
    /// TutorIA Estudantes: asks a minor's guardian to authorize the app (LGPD Art. 14 /
    /// ECA Digital). <paramref name="consentLink"/> opens the API's consent page.
    /// </summary>
    Task SendGuardianConsentEmailAsync(string toEmail, string guardianName, string studentName, string consentLink);

    /// <summary>
    /// Pricing v3 usage alert or monthly report (corrections running low / out, more students than contracted,
    /// institution pool, monthly summary). Counts only, never the formula or percentages; Tutoria's copy
    /// (<c>ForTutoria</c>) never carries student names.
    /// </summary>
    Task SendUsageAlertEmailAsync(string toEmail, string toName, Pricing.UsageEmail email, string languageCode = "pt-br");
}
