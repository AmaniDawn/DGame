using System;
using Newtonsoft.Json;

namespace Unity.Pipeline.Models
{
    /// <summary>
    /// Result of <c>editor get_bug_report_args</c>: the launch arguments the Unity Editor passes to
    /// the external Unity Bug Reporter, as individual values and as the flattened argument list.
    /// </summary>
    [Serializable]
    internal class BugReportArgsResponse
    {
        /// <summary>The project folder, with forward slashes (<c>--unity_project</c>).</summary>
        [JsonProperty("unityProject", NullValueHandling = NullValueHandling.Ignore)]
        public string UnityProject { get; set; }

        /// <summary>The active build target's playback engine folder name (<c>--editor_mode</c>).</summary>
        [JsonProperty("editorMode", NullValueHandling = NullValueHandling.Ignore)]
        public string EditorMode { get; set; }

        /// <summary>
        /// The Editor analytics session id as a decimal string (<c>--editor_analytics_id</c>); a string
        /// because the value exceeds 2^53. Absent when Editor analytics is disabled.
        /// </summary>
        [JsonProperty("editorAnalyticsId", NullValueHandling = NullValueHandling.Ignore)]
        public string EditorAnalyticsId { get; set; }

        /// <summary>"none", "console", "specified", "project" or "global" (<c>--editor_log_option</c>).</summary>
        [JsonProperty("editorLogOption", NullValueHandling = NullValueHandling.Ignore)]
        public string EditorLogOption { get; set; }

        /// <summary>The Editor log file, with forward slashes (<c>--editor_log_path</c>).</summary>
        [JsonProperty("editorLogPath", NullValueHandling = NullValueHandling.Ignore)]
        public string EditorLogPath { get; set; }

        /// <summary>The Player Settings company name (<c>--company_name</c>).</summary>
        [JsonProperty("companyName", NullValueHandling = NullValueHandling.Ignore)]
        public string CompanyName { get; set; }

        /// <summary>The Player Settings product name (<c>--product_name</c>).</summary>
        [JsonProperty("productName", NullValueHandling = NullValueHandling.Ignore)]
        public string ProductName { get; set; }

        /// <summary>The flattened argument list, keys and values as separate unquoted elements.</summary>
        [JsonProperty("args")]
        public string[] Args { get; set; }
    }
}
