namespace ReleaseManager.Models
{
    public class AppSettings
    {
        public string ProjectRootPath { get; set; } = string.Empty;
        public string Owner { get; set; } = string.Empty;
        public string Repo { get; set; } = string.Empty;
        public string GitHubToken { get; set; } = string.Empty;
        public string PackageCertificatePassword { get; set; } = string.Empty;
        public string PackageName { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string MainExecutable { get; set; } = "App.exe";
        public string Architecture { get; set; } = "x64";
    }
}
