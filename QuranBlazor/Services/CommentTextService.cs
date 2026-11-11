using System.Net;
using System.Text.RegularExpressions;

namespace QuranBlazor.Services
{
    public static class CommentTextService
    {
        private static readonly Regex HtmlTags = new("<[^>]*>", RegexOptions.Compiled);

        public static string ToPlainText(string value)
        {
            return string.IsNullOrEmpty(value)
                ? string.Empty
                : WebUtility.HtmlDecode(HtmlTags.Replace(value, " "));
        }
    }
}
