using System.Runtime.CompilerServices;

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Associates facts and tokens with a correlation id without modifying their types or equality.
    /// Entries are held weakly, so tracking never keeps a fact or token alive.
    /// </summary>
    internal static class CorrelationTracker
    {
        private sealed class Box
        {
            public Guid Id;
        }

        private static readonly ConditionalWeakTable<object, Box> Table = new();

        /// <summary>
        /// Returns the id for the object, assigning a new one if it has none.
        /// </summary>
        public static Guid GetOrAssign(object item)
        {
            return Table.GetValue(item, _ => new Box { Id = Guid.NewGuid() }).Id;
        }

        /// <summary>
        /// Gives <paramref name="child"/> the same id as <paramref name="parent"/> (assigning one to the parent if needed).
        /// </summary>
        public static Guid Propagate(object parent, object child)
        {
            var id = GetOrAssign(parent);
            Table.AddOrUpdate(child, new Box { Id = id });
            return id;
        }

        /// <summary>
        /// Looks up an id without assigning one.
        /// </summary>
        public static bool TryGet(object item, out Guid id)
        {
            if (Table.TryGetValue(item, out var box))
            {
                id = box.Id;
                return true;
            }
            id = Guid.Empty;
            return false;
        }
    }
}
