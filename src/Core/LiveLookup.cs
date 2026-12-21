using System;
using System.Collections.Generic;

namespace CompanionSuite.Core
{
    /// <summary>
    /// Maps ids to resolvers that are invoked on every lookup; the resolved object is never stored.
    /// Game objects (skills, attributes, items) belong to the current Game and are created anew for
    /// every loaded save, so a cached instance from an earlier save silently misses every lookup in
    /// the next one. Only the resolvers are kept, which makes the mapping safe to hold statically.
    /// </summary>
    public sealed class LiveLookup<T> where T : class
    {
        private readonly Dictionary<string, Func<T>> _resolvers = new Dictionary<string, Func<T>>();

        /// <summary>Registers how to resolve <paramref name="id"/>; collection-initializer friendly.</summary>
        public void Add(string id, Func<T> resolver)
        {
            if (id == null)
            {
                throw new ArgumentNullException(nameof(id));
            }

            _resolvers.Add(id, resolver ?? throw new ArgumentNullException(nameof(resolver)));
        }

        /// <summary>The object behind <paramref name="id"/> right now, or null for an unknown id.</summary>
        public T Get(string id)
        {
            if (id == null || !_resolvers.TryGetValue(id, out Func<T> resolver))
            {
                return null;
            }

            return resolver();
        }

        /// <summary>Every id that has a resolver.</summary>
        public IEnumerable<string> Ids => _resolvers.Keys;
    }
}
