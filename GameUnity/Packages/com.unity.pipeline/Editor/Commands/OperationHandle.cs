using Newtonsoft.Json.Linq;

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// The <c>operation</c> field of a reply whose work continues after it, such as a compile or an
    /// asynchronous test run. It names the status command to poll for the outcome, so a client can
    /// wait for any such command without knowing it.
    /// </summary>
    static class OperationHandle
    {
        /// <summary>
        /// A handle that polls <paramref name="statusCommand"/>, passing <paramref name="id"/> as
        /// its <c>id</c> argument when there is one. <paramref name="generation"/> is the Editor's
        /// code load count when the reply was sent.
        /// </summary>
        internal static JObject Create(string statusCommand, string id, int generation)
        {
            var args = new JObject();
            var handle = new JObject
            {
                ["status"] = new JObject { ["command"] = statusCommand, ["args"] = args },
                ["generation"] = generation
            };
            if (id != null)
            {
                handle["id"] = id;
                args["id"] = id;
            }
            return handle;
        }
    }
}
