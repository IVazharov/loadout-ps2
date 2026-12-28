using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;

namespace Loadout.App;

/// <summary>
/// What the window does with the view models: a real WPF button, never shown, on every command, and an ear on every property and list. WPF
/// refuses a change of a command or a list from another thread, and the button throws into whoever raised it, as in Loadout.
/// </summary>
internal sealed class Watch
{
    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly List<Button> _buttons = [];
    private readonly List<string> _elsewhere = [];

    /// <summary>How many commands have a button.</summary>
    public int Commands => _buttons.Count;

    /// <summary>What was raised from another thread than the window's.</summary>
    public IReadOnlyList<string> Elsewhere
    {
        get
        {
            lock (_elsewhere)
            {
                return [.. _elsewhere];
            }
        }
    }

    /// <summary>Everything of the App that hangs on this view model.</summary>
    public Watch On(object model)
    {
        if (!_seen.Add(model))
        {
            return this;
        }

        if (model is INotifyPropertyChanged told)
        {
            told.PropertyChanged += (_, e) => Heard(model.GetType().Name + "." + e.PropertyName);
        }

        foreach (var property in model.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
        {
            var type = property.PropertyType;
            if (typeof(ICommand).IsAssignableFrom(type))
            {
                if (property.GetValue(model) is ICommand command && _seen.Add(command))
                {
                    _buttons.Add(new Button { Command = command });
                }
            }
            else if (typeof(ObservableObject).IsAssignableFrom(type))
            {
                if (property.GetValue(model) is { } inner)
                {
                    On(inner);
                }
            }
            else if (typeof(INotifyCollectionChanged).IsAssignableFrom(type) && property.GetValue(model) is INotifyCollectionChanged list && _seen.Add(list))
            {
                list.CollectionChanged += (_, _) => Heard(model.GetType().Name + "." + property.Name);
            }
        }

        return this;
    }

    private void Heard(string what)
    {
        if (!Ui.IsHere)
        {
            lock (_elsewhere)
            {
                _elsewhere.Add(what);
            }
        }
    }
}
