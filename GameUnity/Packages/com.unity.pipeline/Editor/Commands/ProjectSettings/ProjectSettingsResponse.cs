using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Unity.Pipeline.Editor.Commands.ProjectSettings
{
    [Serializable]
    class ProjectSettingsResponse
    {
        /// <summary>Settings group this response is for (e.g. "player", "quality", "time").</summary>
        [JsonProperty("group")]
        public string Group { get; set; }

        /// <summary>True only when a write actually mutated the project (false for get and dry-run).</summary>
        [JsonProperty("applied")]
        public bool Applied { get; set; }

        /// <summary>
        /// True when an applied write is already on disk. False means the change is in the Editor
        /// only and is written by the next project save (File &gt; Save Project, or quitting the Editor).
        /// </summary>
        [JsonProperty("saved")]
        public bool Saved { get; set; }

        /// <summary>True when a write was a preview only (no mutation).</summary>
        [JsonProperty("dryRun")]
        public bool DryRun { get; set; }

        /// <summary>The operation triggers a domain reload; the agent should wait for the editor to settle.</summary>
        [JsonProperty("requiresDomainReload")]
        public bool RequiresDomainReload { get; set; }

        /// <summary>The operation triggers an asset reimport; the agent should wait for it to finish.</summary>
        [JsonProperty("requiresReimport")]
        public bool RequiresReimport { get; set; }

        /// <summary>Changes a <c>set</c> made or, on a dry run, would make.</summary>
        [JsonProperty("changes", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> Changes { get; set; }

        /// <summary>Current settings for the group as a name → value map.</summary>
        [JsonProperty("values")]
        public Dictionary<string, object> Values { get; set; }
    }
}
