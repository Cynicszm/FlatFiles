namespace FlatFiles.TypeMapping
{
    /// <summary>
    ///     Questions about a set of column setters that more than one assembler asks.
    /// </summary>
    internal static class ColumnSetters
    {
        /// <summary>
        ///     Whether any setter takes a column context, which holds the record context.
        /// </summary>
        /// <typeparam name="TEntity">The type the setters write to.</typeparam>
        /// <param name="setters">The setters of the mapping.</param>
        /// <returns>True if a record context reaches code outside the library for every record.</returns>
        /// <remarks>
        ///     A custom mapping that reads a column is the only setter that takes one. The setters are built
        ///     once with the mapping, so the answer does not change over a read.
        /// </remarks>
        public static bool HandOutContext<TEntity>( IColumnSetter<TEntity>[]? setters )
        {
            if (setters is null)
            {
                return true;
            }
            for (int index = 0, count = setters.Length; index != count; ++index)
            {
                if (setters[index].NeedsParsedValue)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
