using System.Reflection;
using Dalamud.Plugin;

namespace EmoteVoice;

/// <summary>
/// Small optional bridge to Glasswork. Reflection keeps EmoteVoice resilient to
/// minor host-constructor changes during Glasswork's prerelease period, while the
/// package itself is pinned in the project file. Delegates are cached once; there
/// is no reflection lookup in the per-frame draw path.
/// </summary>
internal sealed class GlassworkBridge : IDisposable
{
    private readonly object host;
    private readonly PropertyInfo? lookProperty;
    private readonly Type lookType;
    private readonly Action beginFrame;
    private readonly Action endFrame;
    private readonly Action<float, float, bool> drawWindowBackground;
    private bool disposed;
    private bool cachedIsLight;

    public bool IsAvailable { get; private set; }
    public string Status { get; }

    private GlassworkBridge(
        object host,
        PropertyInfo? lookProperty,
        Type lookType,
        Action beginFrame,
        Action endFrame,
        Action<float, float, bool> drawWindowBackground)
    {
        this.host = host;
        this.lookProperty = lookProperty;
        this.lookType = lookType;
        this.beginFrame = beginFrame;
        this.endFrame = endFrame;
        this.drawWindowBackground = drawWindowBackground;
        IsAvailable = true;
        Status = "Glasswork actif";
        SetLook("Eorzea");
    }

    public static GlassworkBridge? TryCreate(Plugin owner, IDalamudPluginInterface pluginInterface, out string status)
    {
        try
        {
            var hostType = FindGlassworkHostType();
            if (hostType is null)
            {
                status = "Glasswork n'a pas exposé son hôte. L'interface classique reste disponible.";
                return null;
            }

            // Prefer Dalamud's documented service-aware object factory. This invokes
            // the host's default constructor and injects its registered services.
            // A constructor-based fallback keeps compatibility with Glasswork builds
            // that do not expose a parameterless host constructor.
            object? host = TryCreateThroughPluginInterface(hostType, pluginInterface, owner);

            if (host is null)
            {
                foreach (var constructor in hostType.GetConstructors(BindingFlags.Instance | BindingFlags.Public)
                             .OrderBy(constructor => constructor.GetParameters().Length))
                {
                    if (!TryResolveArguments(constructor.GetParameters(), owner, pluginInterface, out var arguments))
                        continue;

                    try
                    {
                        host = constructor.Invoke(arguments);
                        if (host is not null)
                            break;
                    }
                    catch
                    {
                        // Try another public constructor. The selected one is cached after creation.
                    }
                }
            }

            if (host is null)
            {
                status = "Impossible d'initialiser Glasswork avec les services Dalamud disponibles. L'interface classique reste disponible.";
                return null;
            }

            var hostTypeActual = host.GetType();
            var beginMethod = hostTypeActual.GetMethod("BeginFrame", BindingFlags.Instance | BindingFlags.Public, binder: null, types: Type.EmptyTypes, modifiers: null);
            var endMethod = hostTypeActual.GetMethod("EndFrame", BindingFlags.Instance | BindingFlags.Public, binder: null, types: Type.EmptyTypes, modifiers: null);
            var backgroundMethod = hostTypeActual.GetMethod(
                "DrawWindowBackground",
                BindingFlags.Instance | BindingFlags.Public,
                binder: null,
                types: new[] { typeof(float), typeof(float), typeof(bool) },
                modifiers: null);
            var lookProperty = hostTypeActual.GetProperty("Look", BindingFlags.Instance | BindingFlags.Public);

            if (beginMethod is null || endMethod is null || backgroundMethod is null || lookProperty is null)
            {
                (host as IDisposable)?.Dispose();
                status = "L'API Glasswork chargée ne correspond pas à l'interface attendue. L'interface classique reste disponible.";
                return null;
            }

            var begin = (Action)beginMethod.CreateDelegate(typeof(Action), host);
            var end = (Action)endMethod.CreateDelegate(typeof(Action), host);
            var background = (Action<float, float, bool>)backgroundMethod.CreateDelegate(typeof(Action<float, float, bool>), host);

            status = "Glasswork actif";
            return new GlassworkBridge(host, lookProperty, lookProperty.PropertyType, begin, end, background);
        }
        catch (Exception ex)
        {
            status = $"Glasswork indisponible : {ex.GetBaseException().Message}. Interface classique utilisée.";
            return null;
        }
    }

    public bool BeginFrame()
    {
        if (!IsAvailable || disposed)
            return false;

        try
        {
            beginFrame();
            return true;
        }
        catch
        {
            IsAvailable = false;
            return false;
        }
    }

    public void EndFrame()
    {
        if (disposed)
            return;

        try { endFrame(); }
        catch { IsAvailable = false; }
    }

    public void DrawWindowBackground()
    {
        if (!IsAvailable || disposed)
            return;

        try { drawWindowBackground(24f, 0.92f, cachedIsLight); }
        catch { IsAvailable = false; }
    }

    public void SetLook(string name)
    {
        if (disposed || lookProperty is null)
            return;

        try
        {
            var method = FindLookFactory(lookType, name);
            if (method is null)
                return;

            var look = method.Invoke(null, null);
            if (look is null)
                return;

            lookProperty.SetValue(host, look);
            cachedIsLight = look.GetType().GetProperty("IsLight", BindingFlags.Instance | BindingFlags.Public)?.GetValue(look) as bool? ?? false;

            var followGameTheme = host.GetType().GetProperty("FollowGameTheme", BindingFlags.Instance | BindingFlags.Public);
            if (followGameTheme?.CanWrite == true && followGameTheme.PropertyType == typeof(bool))
                followGameTheme.SetValue(host, false);

            // Do not let Dalamud's global style override the selected Glasswork Look.
            var followDalamudStyle = host.GetType().GetProperty("FollowDalamudStyle", BindingFlags.Instance | BindingFlags.Public);
            if (followDalamudStyle?.CanWrite == true && followDalamudStyle.PropertyType == typeof(bool))
                followDalamudStyle.SetValue(host, false);
        }
        catch
        {
            // Theme selection is optional; the package's default Look remains usable.
        }
    }

    private static Type? FindGlassworkHostType()
    {
        try { _ = Assembly.Load("Glasswork.Dalamud"); }
        catch { /* The package may already be loaded under a different context/name. */ }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
                     .Where(assembly => assembly.GetName().Name?.StartsWith("Glasswork", StringComparison.OrdinalIgnoreCase) == true))
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(type => type is not null).Cast<Type>().ToArray(); }
            catch { continue; }

            var match = types.FirstOrDefault(type => type.Name == "GlassworkHost" && !type.IsAbstract);
            if (match is not null)
                return match;
        }

        return null;
    }

    private static object? TryCreateThroughPluginInterface(Type hostType, IDalamudPluginInterface pluginInterface, Plugin owner)
    {
        try
        {
            var factory = typeof(IDalamudPluginInterface)
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(method =>
                    method.Name == "Create" &&
                    method.IsGenericMethodDefinition &&
                    method.GetGenericArguments().Length == 1 &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType == typeof(object[]));

            if (factory is null)
                return null;

            var closedFactory = factory.MakeGenericMethod(hostType);
            return closedFactory.Invoke(pluginInterface, new object?[] { new object[] { owner } });
        }
        catch
        {
            return null;
        }
    }

    private static bool TryResolveArguments(ParameterInfo[] parameters, Plugin owner, IDalamudPluginInterface pluginInterface, out object?[] arguments)
    {
        arguments = new object?[parameters.Length];
        for (var index = 0; index < parameters.Length; index++)
        {
            var parameter = parameters[index];
            if (parameter.ParameterType.IsInstanceOfType(owner))
            {
                arguments[index] = owner;
                continue;
            }
            if (parameter.ParameterType.IsInstanceOfType(pluginInterface))
            {
                arguments[index] = pluginInterface;
                continue;
            }
            if (parameter.ParameterType.IsInstanceOfType(pluginInterface.UiBuilder))
            {
                arguments[index] = pluginInterface.UiBuilder;
                continue;
            }

            object? service;
            try { service = pluginInterface.GetService(parameter.ParameterType); }
            catch { service = null; }

            if (service is not null)
            {
                arguments[index] = service;
                continue;
            }

            if (parameter.HasDefaultValue)
            {
                arguments[index] = parameter.DefaultValue;
                continue;
            }

            return false;
        }

        return true;
    }

    private static MethodInfo? FindLookFactory(Type lookType, string name)
    {
        var factory = lookType.GetMethod(name, BindingFlags.Public | BindingFlags.Static, binder: null, types: Type.EmptyTypes, modifiers: null);
        if (factory is not null && factory.ReturnType == lookType)
            return factory;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(type => type is not null).Cast<Type>().ToArray(); }
            catch { continue; }

            foreach (var type in types)
            {
                if (type.Name != "Look")
                    continue;
                var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, binder: null, types: Type.EmptyTypes, modifiers: null);
                if (method?.ReturnType == lookType)
                    return method;
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        (host as IDisposable)?.Dispose();
    }
}
