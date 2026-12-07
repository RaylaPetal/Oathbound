using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Oathbound.Plugin.Tests.Fakes;

/// Any Dalamud service interface, answered by name: a registered handler, else a harmless default.
public class ServiceProxy : DispatchProxy
{
    public Dictionary<string, Func<object?[]?, object?>> Handlers { get; } = new();

    public static T Create<T>(Action<ServiceProxy>? setup = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, ServiceProxy>();
        setup?.Invoke((ServiceProxy)(object)proxy);
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            return null;
        if (Handlers.TryGetValue(targetMethod.Name, out var handler))
            return handler(args);
        return DefaultFor(targetMethod.ReturnType);
    }

    public static object? DefaultFor(Type type)
    {
        if (type == typeof(void))
            return null;
        if (type == typeof(Task))
            return Task.CompletedTask;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(type.GetGenericArguments()[0])
                .Invoke(null, [DefaultFor(type.GetGenericArguments()[0])]);
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}

/// One IPC gate (`ICallGateSubscriber<...>`), routed to the fake IPC hub by its label.
public class GateProxy : DispatchProxy
{
    public string Label = "";
    public FakeIpcHub Hub = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            return null;
        switch (targetMethod.Name)
        {
            case "InvokeFunc":
                return Convert(Hub.Call(Label, args ?? []), targetMethod.ReturnType);
            case "InvokeAction":
                Hub.Call(Label, args ?? []);
                return null;
            case "Subscribe":
                Hub.Subscribe(Label, (Delegate)args![0]!);
                return null;
            case "HasFunction":
            case "HasAction":
                return Hub.Handles(Label);
            default:
                return ServiceProxy.DefaultFor(targetMethod.ReturnType);
        }
    }

    /// Handlers answer with plain values (or object[] for a tuple); this shapes them into what the gate declares.
    public static object? Convert(object? value, Type target)
    {
        if (target == typeof(void) || target == typeof(object))
            return value;
        if (value is null)
            return ServiceProxy.DefaultFor(target);
        if (target.IsInstanceOfType(value))
            return value;
        var underlying = Nullable.GetUnderlyingType(target) ?? target;
        if (underlying.IsEnum)
            return Enum.ToObject(underlying, System.Convert.ToInt64(value));
        if (value is Enum && underlying.IsPrimitive)
            return System.Convert.ChangeType(System.Convert.ToInt64(value), underlying);
        if (underlying.IsPrimitive)
            return System.Convert.ChangeType(value, underlying);
        if (value is object[] items && underlying.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true)
        {
            var types = underlying.GetGenericArguments();
            return Activator.CreateInstance(underlying, items.Select((item, i) => Convert(item, types[i])).ToArray());
        }
        return value;
    }
}

/// What other plugins answer over IPC, by gate label. An unknown label throws like a plugin that isn't loaded.
public sealed class FakeIpcHub
{
    private readonly Dictionary<string, Func<object?[], object?>> handlers = new();
    private readonly Dictionary<string, List<Delegate>> subscribers = new();

    public void Handle(string label, Func<object?[], object?> handler) => handlers[label] = handler;

    public bool Handles(string label) => handlers.ContainsKey(label);

    public object? Call(string label, object?[] args)
    {
        if (!handlers.TryGetValue(label, out var handler))
            throw new InvalidOperationException($"IPC \"{label}\" is not available.");
        return handler(args);
    }

    public void Subscribe(string label, Delegate callback)
    {
        if (!subscribers.TryGetValue(label, out var list))
            subscribers[label] = list = new List<Delegate>();
        list.Add(callback);
    }
}

/// Installs fake Dalamud services into the plugin's static service slots. Tests run one at a time (see
/// AssemblyInfo.cs), so the hub in use is simply the latest one.
public static class FakeDalamud
{
    public static FakeIpcHub Hub { get; private set; } = new();

    private static readonly object Gate = new();
    private static bool installed;

    public static FakeIpcHub Reset()
    {
        lock (Gate)
        {
            Install();
            Hub = new FakeIpcHub();
            return Hub;
        }
    }

    private static void Install()
    {
        if (installed)
            return;
        installed = true;

        SetService("PluginInterface", CreatePluginInterface());
        SetService("Log", ServiceProxy.Create<IPluginLog>());
        SetService("Framework", ServiceProxy.Create<IFramework>());
        SetService("ClientState", ServiceProxy.Create<IClientState>(p => p.Handlers["get_IsLoggedIn"] = _ => true));
        SetService("ObjectTable", ServiceProxy.Create<IObjectTable>(p =>
            p.Handlers["get_LocalPlayer"] = _ => ServiceProxy.Create<Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter>(c =>
                c.Handlers["get_Address"] = _ => (nint)0x1000)));
        SetService("Condition", ServiceProxy.Create<ICondition>(p => p.Handlers["get_Item"] = _ => false));
        SetService("ChatGui", ServiceProxy.Create<IChatGui>());
        SetService("NotificationManager", ServiceProxy.Create<INotificationManager>());
    }

    private static IDalamudPluginInterface CreatePluginInterface() => DispatchProxy.Create<IDalamudPluginInterface, PluginInterfaceProxy>();

    private static void SetService(string name, object value)
    {
        var property = typeof(Plugin).GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Plugin.{name} not found.");
        property.SetValue(null, value);
    }
}

/// `GetIpcSubscriber<...>(label)` hands out a gate bound to the current fake hub; everything else is a no-op.
public class PluginInterfaceProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            return null;
        if (targetMethod.Name == "GetIpcSubscriber" && targetMethod.ReturnType.IsInterface)
        {
            var gate = DispatchProxy.Create(targetMethod.ReturnType, typeof(GateProxy));
            var proxy = (GateProxy)gate;
            proxy.Label = (string)args![0]!;
            proxy.Hub = FakeDalamud.Hub;
            return gate;
        }
        return ServiceProxy.DefaultFor(targetMethod.ReturnType);
    }
}
