using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Models;
using UnityEngine;

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Reports whether the <c>unity-pipeline</c> agent skill is installed, by looking for its
    /// <c>SKILL.md</c> where each AI agent client the Unity CLI installs skills for reads them.
    /// </summary>
    static class SkillInfoCommand
    {
        const string Group = "editor";

        internal const string SkillName = "unity-pipeline";

        const string k_SkillFile = "SKILL.md";
        const string k_InstallCommand = "unity skill install <client> --skill " + SkillName;
        const string k_PackageInstallCommand = "unity pipeline install";

        /// <summary>
        /// Each client's skills folders, as the Unity CLI's <c>skill install</c> writes them: under the
        /// user's home (or, for OpenCode, the XDG config folder) and under the project.
        /// </summary>
        static readonly (string Client, string[] User, string[] Project)[] k_Clients =
        {
            ("claude-code", new[] { ".claude", "skills" }, new[] { ".claude", "skills" }),
            ("grok", new[] { ".grok", "skills" }, new[] { ".grok", "skills" }),
            ("cursor", new[] { ".cursor", "skills" }, new[] { ".cursor", "skills" }),
            ("windsurf", new[] { ".codeium", "windsurf", "skills" }, new[] { ".windsurf", "skills" }),
            ("vscode", new[] { ".copilot", "skills" }, new[] { ".github", "skills" }),
            ("cline", new[] { ".cline", "skills" }, new[] { ".cline", "skills" }),
            ("codex", new[] { ".agents", "skills" }, new[] { ".agents", "skills" }),
            ("opencode", null, new[] { ".opencode", "skills" }),
            ("antigravity", new[] { ".gemini", "config", "skills" }, new[] { ".agents", "skills" }),
            ("qwen", new[] { ".qwen", "skills" }, new[] { ".qwen", "skills" }),
        };

        [CliGroupCommand(Group, "Check whether the unity-pipeline agent skill, which teaches AI agents these commands and their workflows, is installed for an AI agent client, and get the Unity CLI command that installs it",
            Tags = new[] { "editor" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode SkillInfo(CommandContext cmd)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var project = Path.GetDirectoryName(Application.dataPath);
            var info = Describe(home, project, Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"));

            // The human format reads as sentences; every other format gets the result itself.
            var current = CommandExecutionContext.Current;
            if (current?.Result is ResultWriter writer && writer.Format == OutputFormat.Human && current.Std != null)
                cmd.Std.Out.Write(HumanText(info));
            else
                cmd.Result.Write(info);
            return ExitCode.Success;
        }

        /// <summary>
        /// Looks for the skill under <paramref name="home"/>, and under <paramref name="project"/> and
        /// each folder above it up to its repository root, where an agent started in the repository
        /// reads it. OpenCode's user folder is under <paramref name="xdgConfigHome"/>, or
        /// <c>~/.config</c> when it is empty.
        /// </summary>
        internal static SkillInfoResponse Describe(string home, string project, string xdgConfigHome)
        {
            var response = new SkillInfoResponse
            {
                InstallCommand = k_InstallCommand,
                PackageInstallCommand = k_PackageInstallCommand,
            };
            var config = string.IsNullOrEmpty(xdgConfigHome) ? Path.Combine(home ?? "", ".config") : xdgConfigHome;
            var projectFolders = ProjectFolders(project);
            foreach (var (client, user, inProject) in k_Clients)
            {
                var userFolder = user == null ? Path.Combine(config, "opencode", "skills") : Combine(home, user);
                Add(response, client, "user", userFolder);
                foreach (var folder in projectFolders)
                    Add(response, client, "project", Combine(folder, inProject));
            }

            response.Installed = response.Locations.Count > 0;
            response.Message = response.Installed
                ? $"The {SkillName} skill is installed. Load it before driving the Editor with unity command."
                : $"The {SkillName} skill is not installed. Ask the user, then run {k_InstallCommand} (or {k_PackageInstallCommand}).";
            return response;
        }

        /// <summary>
        /// The text the human format prints: whether the skill is installed and where, or how to
        /// install it.
        /// </summary>
        internal static string HumanText(SkillInfoResponse info)
        {
            var text = new StringBuilder();
            if (info.Installed)
            {
                text.AppendLine($"The {SkillName} agent skill is installed:");
                foreach (var location in info.Locations)
                    text.AppendLine($"  {string.Join(", ", location.Clients)} ({location.Scope}): {location.Path}");
                return text.ToString();
            }

            text.AppendLine($"The {SkillName} agent skill is not installed for any AI agent client.");
            text.AppendLine("It teaches AI agents the Pipeline commands and how to drive the Editor with them.");
            text.AppendLine("To install it, ask the user, then run one of:");
            text.AppendLine($"  {info.InstallCommand}");
            text.AppendLine("      <client> is your agent: claude-code, cursor, codex, vscode, windsurf, ...");
            text.AppendLine($"  {info.PackageInstallCommand}");
            text.AppendLine("      installs it for the agent running the command, with the package.");
            return text.ToString();
        }

        /// <summary>
        /// <paramref name="project"/>, then each folder above it up to the repository root (the first
        /// one holding <c>.git</c>). Only the project when it is not inside a repository.
        /// </summary>
        static List<string> ProjectFolders(string project)
        {
            var folders = new List<string>();
            if (string.IsNullOrEmpty(project))
                return folders;
            for (var folder = new DirectoryInfo(project); folder != null; folder = folder.Parent)
            {
                folders.Add(folder.FullName);
                if (Directory.Exists(Path.Combine(folder.FullName, ".git")) || File.Exists(Path.Combine(folder.FullName, ".git")))
                    return folders;
            }
            return new List<string> { project };
        }

        static void Add(SkillInfoResponse response, string client, string scope, string skillsFolder)
        {
            if (string.IsNullOrEmpty(skillsFolder))
                return;
            var file = Path.Combine(skillsFolder, SkillName, k_SkillFile);
            if (!File.Exists(file))
                return;
            var path = file.Replace('\\', '/');
            var location = response.Locations.Find(l => l.Path == path);
            if (location == null)
            {
                location = new SkillLocation { Scope = scope, Path = path };
                response.Locations.Add(location);
            }
            location.Clients.Add(client);
        }

        static string Combine(string root, string[] parts)
        {
            if (string.IsNullOrEmpty(root))
                return null;
            var path = root;
            foreach (var part in parts)
                path = Path.Combine(path, part);
            return path;
        }
    }
}
