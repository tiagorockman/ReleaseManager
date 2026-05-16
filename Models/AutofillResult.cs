using System.Collections.Generic;

namespace ReleaseManager.Models
{
    public class AutofillResult
    {
        public AppSettings Settings { get; set; } = new AppSettings();
        public string Version { get; set; } = string.Empty;
        public string SourceFilePath { get; set; } = string.Empty;
        public List<string> AppliedFields { get; set; } = new List<string>();
        public List<string> Sources { get; set; } = new List<string>();
    }
}
