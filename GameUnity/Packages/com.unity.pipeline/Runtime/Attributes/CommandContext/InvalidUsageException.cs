using System;

namespace Unity.Pipeline.Commands
{
    /// <summary>Thrown by a command when the caller's input is wrong; the run ends as InvalidUsage with its message.</summary>
    public sealed class InvalidUsageException : Exception
    {
        /// <summary>Creates the exception with a message naming the wrong input.</summary>
        /// <param name="message">What is wrong with the input, shown to the caller as the error.</param>
        public InvalidUsageException(string message)
            : base(message)
        {
        }
    }
}
