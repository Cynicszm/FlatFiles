using System;
using FlatFiles.TypeMapping;

namespace FlatFiles
{
    /// <summary>
    ///     Defines the expected format of a record in a file.
    /// </summary>
    public abstract class Schema : ISchema
    {
        /// <summary>
        ///     Initialises a new instance of a Schema.
        /// </summary>
        protected Schema()
        {
        }

        /// <summary>
        ///     Gets the column definitions that make up the schema.
        /// </summary>
        public virtual ColumnCollection ColumnDefinitions { get; } = new();

        /// <summary>
        ///     Whether any column of the schema is given a column context, which holds the record context.
        /// </summary>
        /// <returns>True if a record context reaches code outside the library for an ordinary record.</returns>
        /// <remarks>
        ///     A reader asks this for every record and not once, because a hook, a null formatter or a default
        ///     value can be attached to a column between one record and the next.
        /// </remarks>
        internal bool NeedsColumnContext()
        {
            var definitions = ColumnDefinitions;
            // A plain loop: an enumerator for each record would put back some of the bytes this saves.
            for (int index = 0, count = definitions.Count; index != count; ++index)
            {
                if (definitions[index].IsColumnContextRequired)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        ///     Gets the index of the column with the given name.
        /// </summary>
        /// <param name="columnName">The name of the column to get the index for.</param>
        /// <returns>The index of the column with the given name -or- -1 if the name is not found.</returns>
        public int GetOrdinal( string columnName )
        {
            return ColumnDefinitions.GetOrdinal( columnName );
        }

        /// <summary>
        ///     Adds a column to the schema, using the given definition to define it.
        /// </summary>
        /// <param name="definition">The definition of the column to add.</param>
        /// <returns>The current schema.</returns>
        protected void AddColumnBase( IColumnDefinition definition )
        {
            ColumnDefinitions.AddColumn( definition );
        }

        /// <summary>
        ///     Parses the given values, which are in the same order as the column definitions unless the reader
        ///     matched the columns to a header, in which case each column is told where its value sits.
        /// </summary>
        /// <param name="context">The metadata for the current record being processed.</param>
        /// <param name="values">The values to parse.</param>
        /// <param name="parsedValues">The array to put the parsed objects in, one slot per physical column.</param>
        /// <returns>The parsed objects.</returns>
        internal object?[] ParseValues( IRecoverableRecordContext context, string[] values, object?[] parsedValues )
        {
            var sourceMap = SourceMapOf( context );
            for (int columnIndex = 0, sourceIndex = 0, destinationIndex = 0, columnCount = ColumnDefinitions.Count;
                columnIndex != columnCount;
                ++columnIndex)
            {
                var definition = ColumnDefinitions[columnIndex];
                if (definition is IMetadataColumn)
                {
                    var columnContext = NewColumnContext( context, columnIndex, destinationIndex );
                    var metadata = ParseWithContext( columnContext, string.Empty );
                    parsedValues[destinationIndex] = metadata;
                    ++destinationIndex;
                    continue;
                }
                var source = sourceMap is null ? sourceIndex++ : sourceMap[columnIndex];
                var rawValue = source < 0 ? string.Empty : values[source];
                if (definition.IsIgnored)
                {
                    ParseValue( context, columnIndex, -1, rawValue );
                    continue;
                }
                parsedValues[destinationIndex] = ParseValue( context, columnIndex, destinationIndex, rawValue );
                ++destinationIndex;
            }
            return parsedValues;
        }

        /// <summary>
        ///     Parses the values sitting at the given positions within the record, which are in the same order as
        ///     the column definitions unless the reader matched the columns to a header. Nothing is copied out of
        ///     the record for a column that can read its value from the characters themselves.
        /// </summary>
        /// <param name="context">The metadata for the current record being processed.</param>
        /// <param name="values">The raw values of the record, as ranges within the text they were read from.</param>
        /// <param name="parsedValues">The array to put the parsed objects in, one slot per physical column.</param>
        /// <returns>The parsed objects.</returns>
        internal object?[] ParseValues( IRecoverableRecordContext context, RawRecord values, object?[] parsedValues )
        {
            var sourceMap = SourceMapOf( context );
            for (int columnIndex = 0, sourceIndex = 0, destinationIndex = 0, columnCount = ColumnDefinitions.Count;
                columnIndex != columnCount;
                ++columnIndex)
            {
                var definition = ColumnDefinitions[columnIndex];
                if (definition is IMetadataColumn)
                {
                    var columnContext = NewColumnContext( context, columnIndex, destinationIndex );
                    var metadata = ParseWithContext( columnContext, string.Empty );
                    parsedValues[destinationIndex] = metadata;
                    ++destinationIndex;
                    continue;
                }
                var source = sourceMap is null ? sourceIndex++ : sourceMap[columnIndex];
                var rawValue = source < 0 ? ReadOnlySpan<char>.Empty : values[source];
                if (definition.IsIgnored)
                {
                    ParseValue( context, columnIndex, -1, rawValue );
                    continue;
                }
                parsedValues[destinationIndex] = ParseValue( context, columnIndex, destinationIndex, rawValue );
                ++destinationIndex;
            }
            return parsedValues;
        }

        /// <summary>
        ///     Parses the record straight onto an entity, one column at a time, so that no value is ever an
        ///     <see cref="object" />. A type mapper supplies one setter per column, in the order the schema declares
        ///     them, and takes this path only when every column and member it maps allows it. Where the record's
        ///     values sit is a separate question, answered by the source map when the columns were matched to a
        ///     header.
        /// </summary>
        /// <typeparam name="TEntity">The type being read into.</typeparam>
        /// <param name="context">The metadata for the current record being processed.</param>
        /// <param name="values">The raw values of the record.</param>
        /// <param name="entity">The entity to read into.</param>
        /// <param name="setters">One setter per column that yields a value, in order.</param>
        internal void ParseValues<TEntity>( IRecoverableRecordContext context, RawRecord values, TEntity entity, IColumnSetter<TEntity>[] setters )
        {
            var sourceMap = SourceMapOf( context );
            for (int columnIndex = 0, sourceIndex = 0, destinationIndex = 0, columnCount = ColumnDefinitions.Count;
                columnIndex != columnCount;
                ++columnIndex)
            {
                var definition = ColumnDefinitions[columnIndex];
                if (definition is IMetadataColumn)
                {
                    // Nothing in the record feeds this column, so it takes a destination but no source.
                    var columnContext = NewColumnContext( context, columnIndex, destinationIndex );
                    setters[destinationIndex].SetObject( columnContext, entity, ParseWithContext( columnContext, string.Empty ) );
                    ++destinationIndex;
                    continue;
                }
                var source = sourceMap is null ? sourceIndex++ : sourceMap[columnIndex];
                var rawValue = source < 0 ? ReadOnlySpan<char>.Empty : values[source];
                if (definition.IsIgnored)
                {
                    // An ignored column still runs whatever is attached to it, and still discards the result.
                    ParseValue( context, columnIndex, -1, rawValue );
                    continue;
                }
                ParseValueInto( context, columnIndex, destinationIndex, rawValue, entity, setters[destinationIndex] );
                ++destinationIndex;
            }
        }

        private void ParseValueInto<TEntity>( IRecoverableRecordContext context, int columnIndex, int destinationIndex, ReadOnlySpan<char> rawValue, TEntity entity, IColumnSetter<TEntity> setter )
        {
            if (setter.NeedsParsedValue)
            {
                // A custom reader takes its value as an object and a context of its own. Parsing is left to the
                // method that fills the array of values, so this column is answered exactly as it was when a
                // mapping carrying one had no setters at all - error recovery, the column context rules and what
                // a disabled column context means to the column included - and only this column pays for it.
                var parsed = ParseValue( context, columnIndex, destinationIndex, rawValue );
                setter.SetObject( NewColumnContext( context, columnIndex, destinationIndex ), entity, parsed );
                return;
            }
            var options = context.ExecutionContext.Options;
            var definition = ColumnDefinitions[columnIndex];
            if (options.IsColumnContextDisabled)
            {
                try
                {
                    setter.Set( null, entity, rawValue );
                }
                catch (Exception exception)
                {
                    throw new ColumnProcessingException( definition, destinationIndex, rawValue.ToString(), exception );
                }
                return;
            }
            var columnContext = ColumnContextFor( context, definition, options, columnIndex, destinationIndex );
            try
            {
                setter.Set( columnContext, entity, rawValue );
            }
            catch (Exception exception)
            {
                // A handler's substitution arrives as an object, which is the one value on this path that boxes.
                var recoveryContext = NewColumnContext( context, columnIndex, destinationIndex );
                setter.SetObject( recoveryContext, entity, RecoverParse( recoveryContext, rawValue.ToString(), exception ) );
            }
        }

        /// <summary>
        ///     Where each column's value sits in the record, for a reader that matched the columns to a header by
        ///     name, or null where the values are in the order the columns are. Read once per record rather than
        ///     once per column.
        /// </summary>
        /// <param name="context">The record being read.</param>
        /// <returns>The map, or null.</returns>
        private static int[]? SourceMapOf( IRecoverableRecordContext context )
        {
            return (context.ExecutionContext as ExecutionContextBase)?.SourceMap;
        }

        private object? ParseValue( IRecoverableRecordContext context, int columnIndex, int destinationIndex, ReadOnlySpan<char> rawValue )
        {
            var options = context.ExecutionContext.Options;
            var definition = ColumnDefinitions[columnIndex];
            if (options.IsColumnContextDisabled)
            {
                try
                {
                    return definition.Parse( null, rawValue );
                }
                catch (Exception exception)
                {
                    throw new ColumnProcessingException( definition, destinationIndex, rawValue.ToString(), exception );
                }
            }
            var columnContext = ColumnContextFor( context, definition, options, columnIndex, destinationIndex );
            try
            {
                return definition.Parse( columnContext, rawValue );
            }
            catch (Exception exception)
            {
                // The value is only copied here, where the error carries it to the handler.
                return RecoverParse( NewColumnContext( context, columnIndex, destinationIndex ), rawValue.ToString(), exception );
            }
        }

        private object? ParseValue( IRecoverableRecordContext context, int columnIndex, int destinationIndex, string rawValue )
        {
            var options = context.ExecutionContext.Options;
            var definition = ColumnDefinitions[columnIndex];
            if (options.IsColumnContextDisabled)
            {
                return ParseWithoutContext( definition, destinationIndex, rawValue );
            }
            var columnContext = ColumnContextFor( context, definition, options, columnIndex, destinationIndex );
            try
            {
                return definition.Parse( columnContext, rawValue );
            }
            catch (Exception exception)
            {
                return RecoverParse( NewColumnContext( context, columnIndex, destinationIndex ), rawValue, exception );
            }
        }

        private object? ParseWithContext( IColumnContext columnContext, string rawValue )
        {
            try
            {
                return columnContext.ColumnDefinition.Parse( columnContext, rawValue );
            }
            catch (Exception exception)
            {
                return RecoverParse( columnContext, rawValue, exception );
            }
        }

        private object? RecoverParse( IColumnContext columnContext, string rawValue, Exception exception )
        {
            var columnException = new ColumnProcessingException( columnContext, rawValue, exception );
            if (columnContext.RecordContext is not IRecoverableRecordContext { HasHandler: true } recordContext)
            {
                throw columnException;
            }
            var e = new ColumnErrorEventArgs( columnException );
            recordContext.ProcessError( this, e );
            return !e.IsHandled ? throw columnException : e.Substitution;
        }

        private static object? ParseWithoutContext( IColumnDefinition definition, int position, string rawValue )
        {
            try
            {
                var parsedValue = definition.Parse( null, rawValue );
                return parsedValue;
            }
            catch (Exception exception)
            {
                throw new ColumnProcessingException( definition, position, rawValue, exception );
            }
        }

        /// <summary>
        ///     Formats the given values into the buffer, assuming they are in the same order as the column
        ///     definitions, and lets the handler step in before and after each column so it can add separators and
        ///     edit the column's text in place.
        /// </summary>
        /// <param name="context">The metadata for the record currently being processed.</param>
        /// <param name="values">The values to format.</param>
        /// <param name="destination">The buffer that receives the formatted record.</param>
        /// <param name="handler">Receives a callback before and after each column is formatted.</param>
        internal void FormatValues( IRecoverableRecordContext context, object?[] values, RecordBuffer destination, IFormattedColumnHandler handler )
        {
            var definitions = ColumnDefinitions;
            for (int columnIndex = 0, valueIndex = 0, columnCount = definitions.Count; columnIndex != columnCount; ++columnIndex)
            {
                var definition = definitions[columnIndex];
                handler.ColumnStarting( columnIndex, destination );
                var start = destination.Length;
                if (definition is IMetadataColumn)
                {
                    var columnContext = NewColumnContext( context, columnIndex, valueIndex );
                    FormatWithContext( columnContext, null, destination );
                    ++valueIndex;
                }
                else if (!definition.IsIgnored)
                {
                    FormatValue( context, columnIndex, valueIndex, values[valueIndex], destination );
                    ++valueIndex;
                }
                else
                {
                    FormatValue( context, columnIndex, -1, null, destination );
                }
                handler.ColumnFormatted( columnIndex, start, destination );
            }
        }

        /// <summary>
        ///     Formats a record straight from the entity it is written from, asking each column's getter for its
        ///     member rather than being handed an array of values that were boxed to fill it.
        /// </summary>
        /// <typeparam name="TEntity">The type being written from.</typeparam>
        /// <param name="context">The metadata for the record currently being processed.</param>
        /// <param name="entity">The entity being written.</param>
        /// <param name="getters">One per logical column, in the order the schema declares them.</param>
        /// <param name="destination">The buffer that receives the formatted record.</param>
        /// <param name="handler">Receives a callback before and after each column is formatted.</param>
        internal void FormatValues<TEntity>( IRecoverableRecordContext context, TEntity entity, IColumnGetter<TEntity>[] getters, RecordBuffer destination, IFormattedColumnHandler handler )
        {
            var definitions = ColumnDefinitions;
            for (int columnIndex = 0, valueIndex = 0, columnCount = definitions.Count; columnIndex != columnCount; ++columnIndex)
            {
                var definition = definitions[columnIndex];
                handler.ColumnStarting( columnIndex, destination );
                var start = destination.Length;
                if (definition is IMetadataColumn)
                {
                    // Its value comes from the context rather than from the entity, as when parsing - but a
                    // custom writer is still asked for one and the answer still thrown away, because that is
                    // what happened when this mapping filled an array of values, and a writer doing something
                    // besides returning a value must not stop doing it on this path.
                    var metadataGetter = getters[valueIndex];
                    if (metadataGetter.NeedsColumnContext)
                    {
                        metadataGetter.ReadWith( NewColumnContext( context, columnIndex, valueIndex ), entity );
                    }
                    FormatWithContext( NewColumnContext( context, columnIndex, valueIndex ), null, destination );
                    ++valueIndex;
                }
                else if (!definition.IsIgnored)
                {
                    FormatMember( context, columnIndex, valueIndex, entity, getters[valueIndex], destination );
                    ++valueIndex;
                }
                else
                {
                    FormatValue( context, columnIndex, -1, null, destination );
                }
                handler.ColumnFormatted( columnIndex, start, destination );
            }
        }

        private void FormatMember<TEntity>( IRecoverableRecordContext context, int columnIndex, int valueIndex, TEntity entity, IColumnGetter<TEntity> getter, RecordBuffer destination )
        {
            if (getter.NeedsColumnContext)
            {
                // A custom writer produces an object and takes a context of its own. Formatting is left to the
                // method that writes from the array of values, so this column is written exactly as it was when
                // a mapping carrying one had no getters at all - the column context rules and error recovery
                // included - and only this column pays for it.
                var value = getter.ReadWith( NewColumnContext( context, columnIndex, valueIndex ), entity );
                FormatValue( context, columnIndex, valueIndex, value, destination );
                return;
            }
            var options = context.ExecutionContext.Options;
            var definition = ColumnDefinitions[columnIndex];
            // As when parsing: no context unless the column asks for one, or something fails and the error needs
            // one to describe itself.
            var columnContext = options.IsColumnContextDisabled
                ? null
                : ColumnContextFor( context, definition, options, columnIndex, valueIndex );
            var start = destination.Length;
            try
            {
                getter.Write( columnContext, entity, destination );
            }
            catch (Exception exception)
            {
                // Whatever the column managed to write before it failed must not leak into the record.
                destination.Truncate( start );
                if (options.IsColumnContextDisabled)
                {
                    throw new ColumnProcessingException( definition, valueIndex, getter.Read( entity ), exception );
                }
                RecoverFormat( NewColumnContext( context, columnIndex, valueIndex ), getter.Read( entity ), destination, exception );
            }
        }

        private void FormatValue( IRecoverableRecordContext context, int columnIndex, int valueIndex, object? value, RecordBuffer destination )
        {
            var options = context.ExecutionContext.Options;
            var definition = ColumnDefinitions[columnIndex];
            if (options.IsColumnContextDisabled)
            {
                FormatWithoutContext( definition, valueIndex, value, destination );
                return;
            }
            var columnContext = ColumnContextFor( context, definition, options, columnIndex, valueIndex );
            var start = destination.Length;
            try
            {
                definition.Format( columnContext, value, destination );
            }
            catch (Exception exception)
            {
                destination.Truncate( start );
                RecoverFormat( NewColumnContext( context, columnIndex, valueIndex ), value, destination, exception );
            }
        }

        /// <summary>
        ///     The context to parse or format a column's value with, or null where nothing can look at one.
        /// </summary>
        /// <remarks>
        ///     A column that requires a context can have it seen and kept by user code - a hook, a metadata column,
        ///     one declared outside the library - so it is given a new one every time. A context built only so the
        ///     column can ask what format provider to use is seen by nothing but that lookup, so it is built once
        ///     per column and pointed at each record in turn. Every recovery is given a new one regardless, because
        ///     it reaches a handler that may keep it.
        /// </remarks>
        private static IColumnContext? ColumnContextFor( IRecoverableRecordContext context, IColumnDefinition definition, IOptions options, int physicalIndex, int logicalIndex )
        {
            if (definition.IsColumnContextRequired)
            {
                return NewColumnContext( context, physicalIndex, logicalIndex );
            }
            if (options.FormatProvider is null || definition is ColumnDefinition { UsesFormatProvider: false })
            {
                return null;
            }
            return context.ExecutionContext is ExecutionContextBase holder && context.ExecutionContext.Schema is { } schema
                ? holder.GetColumnContext( context, schema.ColumnDefinitions.Count, physicalIndex, logicalIndex )
                : NewColumnContext( context, physicalIndex, logicalIndex );
        }

        private void FormatWithContext( IColumnContext columnContext, object? value, RecordBuffer destination )
        {
            var start = destination.Length;
            try
            {
                columnContext.ColumnDefinition.Format( columnContext, value, destination );
            }
            catch (Exception exception)
            {
                // Whatever the column managed to write before it failed must not leak into the record.
                destination.Truncate( start );
                RecoverFormat( columnContext, value, destination, exception );
            }
        }

        private void RecoverFormat( IColumnContext columnContext, object? value, RecordBuffer destination, Exception exception )
        {
            var columnException = new ColumnProcessingException( columnContext, value, exception );
            if (columnContext.RecordContext is not IRecoverableRecordContext { HasHandler: true } recordContext)
            {
                throw columnException;
            }
            var e = new ColumnErrorEventArgs( columnException );
            recordContext.ProcessError( this, e );
            if (!e.IsHandled)
            {
                throw columnException;
            }
            destination.Write( ((string?) e.Substitution ?? string.Empty).AsSpan() );
        }

        private static void FormatWithoutContext( IColumnDefinition definition, int position, object? value, RecordBuffer destination )
        {
            try
            {
                definition.Format( null, value, destination );
            }
            catch (Exception exception)
            {
                throw new ColumnProcessingException( definition, position, value, exception );
            }
        }

        private static ColumnContext NewColumnContext( IRecordContext context, int physicalIndex, int logicalIndex )
        {
            return new ColumnContext( context, physicalIndex, logicalIndex );
        }
    }
}
