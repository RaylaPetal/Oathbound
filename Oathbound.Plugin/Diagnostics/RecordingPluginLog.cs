using System;
using System.Linq;
using Dalamud.Plugin.Services;
using Serilog;
using Serilog.Events;

namespace Oathbound.Plugin.Diagnostics;

/// Forwards everything to Dalamud's logger and keeps Information and above for the Diagnostics tab, so every
/// existing Plugin.Log call feeds it without changes.
public sealed class RecordingPluginLog(IPluginLog inner) : IPluginLog
{
    public ILogger Logger => inner.Logger;

    public LogEventLevel MinimumLogLevel
    {
        get => inner.MinimumLogLevel;
        set => inner.MinimumLogLevel = value;
    }

    public void Fatal(string messageTemplate, params object[] values) { inner.Fatal(messageTemplate, values); Record(LogEventLevel.Fatal, null, messageTemplate, values); }
    public void Fatal(Exception? exception, string messageTemplate, params object[] values) { inner.Fatal(exception, messageTemplate, values); Record(LogEventLevel.Fatal, exception, messageTemplate, values); }
    public void Error(string messageTemplate, params object[] values) { inner.Error(messageTemplate, values); Record(LogEventLevel.Error, null, messageTemplate, values); }
    public void Error(Exception? exception, string messageTemplate, params object[] values) { inner.Error(exception, messageTemplate, values); Record(LogEventLevel.Error, exception, messageTemplate, values); }
    public void Warning(string messageTemplate, params object[] values) { inner.Warning(messageTemplate, values); Record(LogEventLevel.Warning, null, messageTemplate, values); }
    public void Warning(Exception? exception, string messageTemplate, params object[] values) { inner.Warning(exception, messageTemplate, values); Record(LogEventLevel.Warning, exception, messageTemplate, values); }
    public void Information(string messageTemplate, params object[] values) { inner.Information(messageTemplate, values); Record(LogEventLevel.Information, null, messageTemplate, values); }
    public void Information(Exception? exception, string messageTemplate, params object[] values) { inner.Information(exception, messageTemplate, values); Record(LogEventLevel.Information, exception, messageTemplate, values); }
    public void Info(string messageTemplate, params object[] values) => Information(messageTemplate, values);
    public void Info(Exception? exception, string messageTemplate, params object[] values) => Information(exception, messageTemplate, values);
    public void Debug(string messageTemplate, params object[] values) => inner.Debug(messageTemplate, values);
    public void Debug(Exception? exception, string messageTemplate, params object[] values) => inner.Debug(exception, messageTemplate, values);
    public void Verbose(string messageTemplate, params object[] values) => inner.Verbose(messageTemplate, values);
    public void Verbose(Exception? exception, string messageTemplate, params object[] values) => inner.Verbose(exception, messageTemplate, values);

    public void Write(LogEventLevel level, Exception? exception, string messageTemplate, params object[] values)
    {
        inner.Write(level, exception, messageTemplate, values);
        Record(level, exception, messageTemplate, values);
    }

    private void Record(LogEventLevel level, Exception? exception, string messageTemplate, object[] values)
    {
        if (level < LogEventLevel.Information)
            return;
        try
        {
            var message = values.Length > 0 && inner.Logger.BindMessageTemplate(messageTemplate, values, out var template, out var properties)
                ? template.Render(properties.ToDictionary(p => p.Name, p => p.Value))
                : messageTemplate;
            if (exception is not null)
                message += $" ({exception.GetType().Name}: {exception.Message}{Where(exception)})";
            DiagnosticsLog.Add(level, message);
        }
        catch
        {
            // Never let the diagnostics copy break logging itself.
        }
    }

    /// Only the method that threw (its type and name), never a file path, so the report stays shareable.
    private static string Where(Exception exception) =>
        exception.TargetSite is { } method ? $" at {method.DeclaringType?.Name}.{method.Name}" : "";
}
