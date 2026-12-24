using System.IO;
using System.Text;

namespace Unity.Pipeline.Commands
{
    /// <summary>
    /// Forwards everything to an inner writer and keeps a copy of the first characters, up to a cap.
    /// Not thread-safe on its own: wrap it with <see cref="TextWriter.Synchronized"/>.
    /// </summary>
    sealed class BoundedTeeWriter : TextWriter
    {
        readonly TextWriter m_Inner;
        readonly StringBuilder m_Copy = new StringBuilder();
        readonly int m_MaxChars;

        public BoundedTeeWriter(TextWriter inner, int maxChars)
        {
            m_Inner = inner;
            m_MaxChars = maxChars;
        }

        /// <summary>What was written, up to the cap.</summary>
        public string Captured => m_Copy.ToString();

        /// <summary>Whether more was written than the cap kept.</summary>
        public bool Truncated { get; private set; }

        public override Encoding Encoding => m_Inner.Encoding;

        public override void Write(char value)
        {
            m_Inner.Write(value);
            Copy(value);
        }

        public override void Write(string value)
        {
            m_Inner.Write(value);
            if (value != null)
                Copy(value, 0, value.Length);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            m_Inner.Write(buffer, index, count);
            var room = m_MaxChars - m_Copy.Length;
            if (count > room)
                Truncated = true;
            if (room > 0)
                m_Copy.Append(buffer, index, count < room ? count : room);
        }

        public override void Flush() => m_Inner.Flush();

        void Copy(char value)
        {
            if (m_Copy.Length < m_MaxChars)
                m_Copy.Append(value);
            else
                Truncated = true;
        }

        void Copy(string value, int index, int count)
        {
            var room = m_MaxChars - m_Copy.Length;
            if (count > room)
                Truncated = true;
            if (room > 0)
                m_Copy.Append(value, index, count < room ? count : room);
        }
    }
}
