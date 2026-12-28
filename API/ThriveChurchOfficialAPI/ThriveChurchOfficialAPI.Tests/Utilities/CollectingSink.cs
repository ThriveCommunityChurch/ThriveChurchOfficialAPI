using Serilog.Core;
using Serilog.Events;
using System.Text;

namespace ThriveChurchOfficialAPI.Tests.Utilities
{
    /// <summary>
    /// Keeps every rendered log message, without the quotes around strings
    /// </summary>
    internal sealed class CollectingSink : ILogEventSink
    {
        private readonly StringBuilder _lines = new();

        public void Emit(LogEvent logEvent) => _lines.AppendLine(logEvent.RenderMessage().Replace("\"", ""));

        public override string ToString() => _lines.ToString();
    }
}
