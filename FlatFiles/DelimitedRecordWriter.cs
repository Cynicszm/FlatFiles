using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FlatFiles.Properties;
using FlatFiles.TypeMapping;

namespace FlatFiles
{
    internal sealed class DelimitedRecordWriter( TextWriter writer, DelimitedSchema? schema, DelimitedOptions? options ) : IFormattedColumnHandler
    {
        private readonly DelimitedSchemaInjector? injector;
        private readonly RecordBuffer buffer = new();
        private ExecutionContextCache<DelimitedSchema, DelimitedExecutionContext>? executionContexts;

        public DelimitedRecordWriter( TextWriter writer, DelimitedSchemaInjector injector, DelimitedOptions? options )
            : this( writer, (DelimitedSchema?) null, options )
        {
            this.injector = injector;
        }

        public DelimitedSchema? ActualSchema { get; } = schema;

        public DelimitedSchema? Schema => GetSchema( [] );

        public DelimitedOptions Options { get; } = options is null ? new DelimitedOptions() : options.Clone();

        public DelimitedRecordContext? Metadata { get; private set; }

        public event EventHandler<ColumnErrorEventArgs>? ColumnError;

        public int PhysicalRecordNumber { get; set; }

        public int LogicalRecordNumber { get; set; }

        public void WriteRecord( object?[] values )
        {
            FormatRecord( values );
            writer.Write( buffer.WrittenSpan );
        }

        public async Task WriteRecordAsync( object?[] values, CancellationToken cancellationToken = default )
        {
            FormatRecord( values );
            await writer.WriteAsync( buffer.WrittenMemory, cancellationToken ).ConfigureAwait( false );
        }

        /// <summary>
        ///     Formats the record into the buffer: each value is formatted by its column straight into the buffer,
        ///     quoted in place if it needs to be, and separated from the next. The record is then written in one go.
        /// </summary>
        public void WriteRecord<TEntity>( TEntity entity, IColumnGetter<TEntity>[] getters )
        {
            FormatRecord( entity, getters );
            writer.Write( buffer.WrittenSpan );
        }

        public async Task WriteRecordAsync<TEntity>( TEntity entity, IColumnGetter<TEntity>[] getters, CancellationToken cancellationToken = default )
        {
            FormatRecord( entity, getters );
            await writer.WriteAsync( buffer.WrittenMemory, cancellationToken ).ConfigureAwait( false );
        }

        /// <summary>
        ///     Formats a record from the entity it comes from. The schema is the one the writer was built with:
        ///     this path is only taken where nothing chooses a schema per record, there being no values to choose
        ///     one by.
        /// </summary>
        private void FormatRecord<TEntity>( TEntity entity, IColumnGetter<TEntity>[] getters )
        {
            var currentSchema = ActualSchema!;
            // The context is the only object this path allocates for each record, so one instance serves the
            // whole write where nothing can see it.
            var currentContext = CanShareContext( currentSchema, getters )
                ? SharedContext( currentSchema )
                : NewRecordContext( currentSchema );
            Metadata = currentContext;
            try
            {
                if (getters.Length != currentSchema.ColumnDefinitions.PhysicalCount)
                {
                    throw new RecordProcessingException( currentContext, Resources.WrongNumberOfValues );
                }
                currentContext.ColumnError += ColumnError;
                buffer.Clear();
                currentSchema.FormatValues( currentContext, entity, getters, buffer, this );
            }
            catch
            {
                // An exception that leaves here carries the record context with it. A column error that no
                // handler takes leaves as a ColumnProcessingException. The writer does not catch that type. So
                // a retire where the writer reports a record error does not cover every case.
                sharedContext = null;
                throw;
            }
        }

        /// <summary>
        ///     Whether a record can be written without the values being worked out first, which it cannot where an
        ///     injector picks the schema from them.
        /// </summary>
        public bool CanWriteFromEntity => injector is null && ActualSchema is not null;

        private void FormatRecord( object?[] values )
        {
            var currentSchema = GetSchema( values ) ?? DelimitedSchema.BuildDynamicSchema( Options, values.Length );
            var currentContext = NewRecordContext( currentSchema );
            Metadata = currentContext;
            if (values.Length != currentSchema.ColumnDefinitions.PhysicalCount)
            {
                throw new RecordProcessingException( currentContext, Resources.WrongNumberOfValues );
            }
            currentContext.ColumnError += ColumnError;
            buffer.Clear();
            currentSchema.FormatValues( currentContext, values, buffer, this );
        }

        void IFormattedColumnHandler.ColumnStarting( int columnIndex, RecordBuffer destination )
        {
            if (columnIndex != 0)
            {
                destination.Write( Options.Separator.AsSpan() );
            }
        }

        void IFormattedColumnHandler.ColumnFormatted( int columnIndex, int start, RecordBuffer destination )
        {
            Escape( start );
        }

        /// <summary>
        ///     Whether one context instance can serve every record of this write.
        /// </summary>
        /// <typeparam name="TEntity">The type the getters read from.</typeparam>
        /// <param name="currentSchema">The schema the record is written with.</param>
        /// <param name="getters">The getters of the mapping.</param>
        /// <returns>True if nothing sees the context for an ordinary record.</returns>
        /// <remarks>
        ///     The schema is asked for every record, because a formatting hook, a null formatter or a default
        ///     value can be attached to a column between two records. A handler for a record error or a column
        ///     error is not asked about: it sees a context only when a record or a value is bad, so the instance
        ///     is shared and retired as soon as it is handed over.
        /// </remarks>
        private static bool CanShareContext<TEntity>( DelimitedSchema currentSchema, IColumnGetter<TEntity>[] getters )
        {
            return !currentSchema.NeedsColumnContext() && !ColumnGetters.NeedsContext( getters );
        }

        /// <summary>
        ///     Stops using the shared instance. The writer calls this where a record error leaves the library.
        /// </summary>
        /// <remarks>
        ///     Formatting retires the instance on anything it throws. This call covers the one case that does
        ///     not reach that code. A writer can take values for one record and an entity for another. A write
        ///     that takes values can report an error against the context that an earlier entity write left.
        /// </remarks>
        public void RetireSharedContext()
        {
            sharedContext = null;
        }

        private DelimitedRecordContext SharedContext( DelimitedSchema currentSchema )
        {
            if (sharedContext is not null && sharedContext.WasSeen)
            {
                // A column error handler received this instance. It may have kept it.
                sharedContext = null;
            }
            var executionContext = (executionContexts ??= new ExecutionContextCache<DelimitedSchema, DelimitedExecutionContext>( s => new DelimitedExecutionContext( s!, Options.Clone() ) )).Get( currentSchema );
            sharedContext ??= new DelimitedRecordContext( executionContext );
            sharedContext.Reuse( executionContext, PhysicalRecordNumber, LogicalRecordNumber, null, null );
            return sharedContext;
        }

        // Retired as soon as it is given to anything that can keep it, so what is handed out is never
        // written to again.
        private DelimitedRecordContext? sharedContext;

        private DelimitedRecordContext NewRecordContext( DelimitedSchema currentSchema )
        {
            var executionContext = (executionContexts ??= new ExecutionContextCache<DelimitedSchema, DelimitedExecutionContext>( s => new DelimitedExecutionContext( s!, Options.Clone() ) )).Get( currentSchema );
            return new DelimitedRecordContext( executionContext )
            {
                PhysicalRecordNumber = PhysicalRecordNumber,
                LogicalRecordNumber = LogicalRecordNumber
            };
        }

        internal DelimitedSchema? GetSchema( object?[] values )
        {
            return injector is null ? ActualSchema : injector.GetSchema( values );
        }

        /// <summary>
        ///     Quotes the value that begins at <paramref name="start" /> and runs to the end of the buffer, if the
        ///     options call for it, doubling any quote characters it contains.
        /// </summary>
        private void Escape( int start )
        {
            var value = buffer.WrittenSpan[start..];
            if (!NeedsEscaping( value ))
            {
                return;
            }
            var quote = Options.Quote;
            var length = value.Length;
            var quoteCount = value.Count( quote );
            // Work backwards from the end so every character is moved before its old position is overwritten:
            // the write index starts two ahead of the read index and only gets further ahead at each doubled quote.
            var escaped = buffer.Extend( start, length + quoteCount + 2 );
            var write = escaped.Length - 1;
            escaped[write--] = quote;
            for (var read = length - 1; read >= 0; --read)
            {
                var character = escaped[read];
                escaped[write--] = character;
                if (character == quote)
                {
                    escaped[write--] = quote;
                }
            }
            escaped[0] = quote;
        }

        private bool NeedsEscaping( ReadOnlySpan<char> value )
        {
            switch (Options.QuoteBehaviour)
            {
                case QuoteBehaviour.AlwaysQuote:
                    return true;
                case QuoteBehaviour.Never:
                    return false;
            }
            // Don't escape empty strings.
            if (value.IsEmpty)
            {
                return false;
            }
            // Escape strings beginning or ending in whitespace.
            if (char.IsWhiteSpace( value[0] ) || char.IsWhiteSpace( value[^1] ))
            {
                return true;
            }
            // Escape strings containing the separator.
            if (value.Contains( Options.Separator.AsSpan(), StringComparison.Ordinal ))
            {
                return true;
            }
            // Escape strings containing the record separator.
            if (Options.RecordSeparator is not null && value.Contains( Options.RecordSeparator.AsSpan(), StringComparison.Ordinal ))
            {
                return true;
            }
            // Escape strings containing quotes.
            return value.Contains( Options.Quote );
        }

        public void WriteSchema()
        {
            if (ActualSchema is null)
            {
                return;
            }
            FormatSchema( ActualSchema );
            writer.Write( buffer.WrittenSpan );
        }

        public async Task WriteSchemaAsync( CancellationToken cancellationToken = default )
        {
            if (ActualSchema is null)
            {
                return;
            }
            FormatSchema( ActualSchema );
            await writer.WriteAsync( buffer.WrittenMemory, cancellationToken ).ConfigureAwait( false );
        }

        private void FormatSchema( DelimitedSchema currentSchema )
        {
            buffer.Clear();
            var definitions = currentSchema.ColumnDefinitions;
            for (int columnIndex = 0, columnCount = definitions.Count; columnIndex != columnCount; ++columnIndex)
            {
                if (columnIndex != 0)
                {
                    buffer.Write( Options.Separator.AsSpan() );
                }
                var start = buffer.Length;
                buffer.Write( definitions[columnIndex].ColumnName.AsSpan() );
                Escape( start );
            }
        }

        public void WriteRecordSeparator()
        {
            var separator = Options.RecordSeparator ?? Environment.NewLine;
            writer.Write( separator );
        }

        public async Task WriteRecordSeparatorAsync( CancellationToken cancellationToken = default )
        {
            var separator = Options.RecordSeparator ?? Environment.NewLine;
            await writer.WriteAsync( separator.AsMemory(), cancellationToken ).ConfigureAwait( false );
        }

        public void WriteRaw( string data )
        {
            writer.Write( data );
        }

        public Task WriteRawAsync( string data, CancellationToken cancellationToken = default )
        {
            return writer.WriteAsync( data.AsMemory(), cancellationToken );
        }
    }
}
