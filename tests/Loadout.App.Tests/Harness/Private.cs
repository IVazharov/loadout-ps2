using System.Reflection;

namespace Loadout.App;

/// <summary>A page's own step, where a person's way to it is a dialog of Windows.</summary>
internal static class Private
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static object? Call(object model, string method, params object?[] with)
    {
        var found = model.GetType().GetMethods(All).Where(each => each.Name == method && each.GetParameters().Length == with.Length).ToList();
        Assert.True(found.Count == 1, model.GetType().Name + " has no one " + method + " with " + with.Length + " parameters.");
        return found[0].Invoke(model, with);
    }

    /// <summary>What a page holds and shows nobody.</summary>
    public static object? Get(object model, string field) => model.GetType().GetField(field, All)!.GetValue(model);

    public static void Set(object model, string field, object? value) => model.GetType().GetField(field, All)!.SetValue(model, value);
}
