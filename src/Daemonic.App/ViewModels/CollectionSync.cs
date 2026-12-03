using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Daemonic.App.ViewModels;

internal static class CollectionSync
{
    /// <summary>
    /// Makes <paramref name="target"/> equal to <paramref name="desired"/> with minimal changes,
    /// so list controls keep their selection and scroll position.
    /// </summary>
    public static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> desired) where T : class
    {
        HashSet<T> wanted = new(desired, ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (int i = 0; i < desired.Count; i++)
        {
            T item = desired[i];
            if (i < target.Count && ReferenceEquals(target[i], item))
            {
                continue;
            }

            int existing = target.IndexOf(item);
            if (existing >= 0)
            {
                target.Move(existing, i);
            }
            else
            {
                target.Insert(i, item);
            }
        }
    }
}
