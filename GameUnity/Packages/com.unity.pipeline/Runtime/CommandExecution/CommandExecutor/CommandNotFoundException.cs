using System;
using Newtonsoft.Json.Linq;

namespace Unity.Pipeline
{
    /// <summary>
    /// Thrown when a request names a command the registry does not hold. /api/exec answers it
    /// with "Command Not Found"; any other <see cref="InvalidOperationException"/> is a command
    /// that ran and failed. It derives from <see cref="InvalidOperationException"/> so a caller
    /// that only catches that type keeps seeing it.
    /// </summary>
    internal sealed class CommandNotFoundException : InvalidOperationException
    {
        /// <summary>The name that matched no registered command.</summary>
        public string CommandName { get; }

        /// <summary>The message as fields (<c>error</c>, <c>group</c>, <c>candidates</c>, <c>groups</c>), for a client that asked for JSON; null when there are none.</summary>
        public JObject Details { get; }

        public CommandNotFoundException(string commandName, string message, JObject details = null)
            : base(message)
        {
            CommandName = commandName;
            Details = details;
        }
    }
}
