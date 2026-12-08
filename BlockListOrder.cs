using System;
using System.Collections.Generic;
using System.Linq;

namespace BigscreenModeratorAlerts
{
    internal static class BlockListOrder
    {
        public static List<T> NewestFirst<T>(IEnumerable<T> items, Func<T, long> timestamp)
        {
            return items.OrderByDescending(timestamp).ToList();
        }
    }
}
