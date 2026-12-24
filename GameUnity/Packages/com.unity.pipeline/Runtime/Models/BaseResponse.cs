using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Unity.Pipeline.Models
{
    /// <summary>
    /// Base class for all responses. Serve also as the base class for all errors.
    /// </summary>
    [Serializable]
    public class BaseResponse
    {
        /// <summary>
        /// Response message if no error
        /// </summary>
        [JsonProperty("message")]
        public string Message { get; set; }

        /// <summary>Non-fatal warnings for the caller; null when there are none.</summary>
        [JsonProperty("warnings", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> Warnings { get; set; }

        /// <summary>
        /// Error message if the command failed.
        /// </summary>
        [JsonProperty("error")]
        public string Error { get; set; }

        /// <summary>
        /// Additional error details for debugging.
        /// </summary>
        [JsonProperty("errorDetails")]
        public string ErrorDetails { get; set; }

        /// <summary>When the response was created.</summary>
        [JsonProperty("executedAt")]
        public DateTime ExecutedAt { get; set; }

        /// <summary>
        /// Create a failed execution response.
        /// </summary>
        /// <param name="error">Error message.</param>
        /// <param name="errorDetails">Additional error details for debugging.</param>
        /// <returns>A response with <see cref="Error"/>/<see cref="ErrorDetails"/> set.</returns>
        public static BaseResponse Failure(string error, string errorDetails)
        {
            return new BaseResponse
            {
                ExecutedAt = DateTime.UtcNow,
                Error = error,
                ErrorDetails = errorDetails
            };
        }
    }
}