namespace FlatFiles.TypeMapping
{
    /// <summary>
    ///     Questions about a set of column getters that the writer asks.
    /// </summary>
    internal static class ColumnGetters
    {
        /// <summary>
        ///     Whether any getter takes a column context, which holds the record context.
        /// </summary>
        /// <typeparam name="TEntity">The type the getters read from.</typeparam>
        /// <param name="getters">The getters of the mapping.</param>
        /// <returns>True if a record context reaches code outside the library for every record.</returns>
        /// <remarks>
        ///     A custom mapping that writes a column is the only getter that takes one.
        /// </remarks>
        public static bool NeedsContext<TEntity>( IColumnGetter<TEntity>[]? getters )
        {
            if (getters is null)
            {
                return true;
            }
            for (int index = 0, count = getters.Length; index != count; ++index)
            {
                if (getters[index].NeedsColumnContext)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
