using System.Reflection;
using Lumina.Data;
using Lumina.Data.Structs;

namespace Oathbound.Plugin.Tests;

/// Parses a file's bytes with Lumina's own reader, without a game install.
internal static class LuminaParse
{
    public static T Load<T>(byte[] data) where T : FileResource, new()
    {
        var file = new T();
        var type = typeof(FileResource);
        type.GetProperty(nameof(FileResource.Data))!.SetValue(file, data);
        type.GetProperty(nameof(FileResource.Reader))!.SetValue(file, new LuminaBinaryReader(data, PlatformId.Win32));
        file.LoadFile();
        return file;
    }
}
