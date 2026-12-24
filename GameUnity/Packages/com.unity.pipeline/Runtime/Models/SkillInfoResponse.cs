using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Unity.Pipeline.Models
{
    /// <summary>
    /// Result of <c>skill_info</c>: where the <c>unity-pipeline</c> agent skill is installed for AI
    /// agent clients, and the commands that install it.
    /// </summary>
    [Serializable]
    internal class SkillInfoResponse
    {
        /// <summary>Whether at least one client loads the skill.</summary>
        [JsonProperty("installed")]
        public bool Installed { get; set; }

        /// <summary>Each copy found, user-wide or in the project.</summary>
        [JsonProperty("locations")]
        public List<SkillLocation> Locations { get; set; } = new List<SkillLocation>();

        /// <summary>The Unity CLI command that installs the skill for one client.</summary>
        [JsonProperty("installCommand")]
        public string InstallCommand { get; set; }

        /// <summary>The Unity CLI command that installs or upgrades the package and the skill together.</summary>
        [JsonProperty("packageInstallCommand")]
        public string PackageInstallCommand { get; set; }

        /// <summary>One sentence for the reader: where the skill is, or how to install it.</summary>
        [JsonProperty("message")]
        public string Message { get; set; }
    }

    /// <summary>One copy of the skill.</summary>
    [Serializable]
    internal class SkillLocation
    {
        /// <summary>
        /// The Unity CLI's keys for the clients that read this copy, such as <c>claude-code</c>.
        /// Several when they share a skills folder, as <c>codex</c> and <c>antigravity</c> share <c>.agents/skills</c>.
        /// </summary>
        [JsonProperty("clients")]
        public List<string> Clients { get; set; } = new List<string>();

        /// <summary><c>user</c> for the client's own skills folder, <c>project</c> for the project's.</summary>
        [JsonProperty("scope")]
        public string Scope { get; set; }

        /// <summary>The skill's <c>SKILL.md</c>, with forward slashes.</summary>
        [JsonProperty("path")]
        public string Path { get; set; }
    }
}
