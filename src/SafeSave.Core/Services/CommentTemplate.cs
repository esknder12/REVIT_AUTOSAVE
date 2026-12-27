using System;
using System.Globalization;

namespace SafeSave.Core.Services
{
    /// <summary>
    /// Sync comment tokens: {user} {time} {date} {datetime} {project}.
    /// Unknown tokens are left untouched so a template never silently loses text.
    /// </summary>
    public static class CommentTemplate
    {
        public const string DefaultTemplate = "SafeSave {user} {time}";

        public static string Format(string template, string user, string projectName, DateTime now)
        {
            string text = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template;
            string userName = string.IsNullOrWhiteSpace(user) ? Environment.UserName : user;
            string project = string.IsNullOrWhiteSpace(projectName) ? "Project" : projectName;

            text = ReplaceToken(text, "user", userName);
            text = ReplaceToken(text, "project", project);
            text = ReplaceToken(text, "time", now.ToString("HH:mm", CultureInfo.InvariantCulture));
            text = ReplaceToken(text, "date", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            text = ReplaceToken(text, "datetime", now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            return text;
        }

        private static string ReplaceToken(string text, string token, string value)
        {
            string open = "{" + token + "}";
            string result = text;
            int index;
            while ((index = result.IndexOf(open, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                result = result.Substring(0, index) + value + result.Substring(index + open.Length);
            }
            return result;
        }
    }
}
