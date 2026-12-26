using System;

namespace FolderLock.Core
{
    /// <summary>
    /// Selects a public-wide-web HTTPS recovery page. The static page never receives
    /// the recovery code (it travels only in the URL fragment, which browsers do not
    /// send to the server), so no cloud account or data upload is needed.
    /// </summary>
    public static class RecoveryPageCatalog
    {
        private const string GitHubPages =
            "https://qing071548.github.io/FolderLock/recovery.html";

        public static string BuildTicketUrl(string ticketToken)
        {
            return ChooseBaseUrl() + "#t=" + ticketToken;
        }

        public static string ChooseBaseUrl()
        {
            string forced = Environment.GetEnvironmentVariable("FOLDERLOCK_RECOVERY_BASE_URL");
            if (!String.IsNullOrWhiteSpace(forced)) return forced.Trim();

            // GitHub Pages serves this file as text/html (unlike raw GitHub and
            // jsDelivr, which serve .html as text/plain). Keep the page as a
            // normally rendered HTTPS web page.
            return GitHubPages;
        }
    }
}
