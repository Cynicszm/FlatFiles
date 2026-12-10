using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlatFiles.Properties;

namespace FlatFiles
{
    /// <summary>
    ///     Extracts records from a file that has value in fixed-length columns.
    /// </summary>
    public sealed class FixedLengthReader : IReaderWithMetadata, IRawValueSource
    {
        private readonly FixedLengthRecordParser parser;
        private readonly FixedLengthSchemaSelector? schemaSelector;
        private readonly FixedLengthSchema? schema;
        private readonly FixedLengthOptions options;
        private int physicalRecordNumber;
        private int logicalRecordNumber;
        private IRecordContext? recordContext;
        private object?[]? values;
        private bool endOfFile;
        private bool hasError;
        private int generation;
        // One set of ranges for the whole read. A record context only reads them while its record is current, so
        // there is no reason to hand each record an array of its own.
        private ValueRange[] valueRanges = new ValueRange[16];
        private int valueCount;
        private string? currentRecord;

        int IRawValueSource.Generation => generation;

        string[] IRawValueSource.MaterialiseValues()
        {
            return currentRecord is null
                ? []
                : ValueRange.Materialise( currentRecord, string.Empty, valueRanges.AsSpan( 0, valueCount ) );
        }

        /// <summary>
        ///     Initialises a new FixedLengthReader with the given schema.
        /// </summary>
        /// <param name="reader">A reader over the fixed-length document.</param>
        /// <param name="schema">The schema of the fixed-length document.</param>
        /// <param name="options">The options controlling how the fixed-length document is read.</param>
        /// <exception cref="ArgumentNullException">The reader is null.</exception>
        /// <exception cref="ArgumentNullException">The schema is null.</exception>
        public FixedLengthReader( TextReader reader, FixedLengthSchema schema, FixedLengthOptions? options = null )
            : this( reader, schema, options, true )
        {
        }

        /// <summary>
        ///     Initialises a new FixedLengthReader with the given schema.
        /// </summary>
        /// <param name="reader">A reader over the fixed-length document.</param>
        /// <param name="schemaSelector">The schema selector configured to determine the schema dynamically.</param>
        /// <param name="options">The options controlling how the fixed-length document is read.</param>
        /// <exception cref="ArgumentNullException">The reader is null.</exception>
        /// <exception cref="ArgumentNullException">The schema selector is null.</exception>
        public FixedLengthReader( TextReader reader, FixedLengthSchemaSelector schemaSelector, FixedLengthOptions? options = null )
            : this( reader, null, options, false )
        {
            this.schemaSelector = schemaSelector ?? throw new ArgumentNullException( nameof( schemaSelector ) );
        }

        /// <summary>
        ///     Initialises a new FixedLengthReader over a stream, with the given schema.
        /// </summary>
        /// <param name="stream">A stream over the fixed-length document.</param>
        /// <param name="encoding">The encoding to read the stream as, or null for UTF-8.</param>
        /// <remarks>
        ///     A byte order mark is honoured whatever encoding is asked for, and taken off the text rather than
        ///     left to become part of the first value. The stream is left open: a reader does not own what it was
        ///     handed.
        /// </remarks>
        /// <param name="schema">The schema of the fixed-length document.</param>
        /// <param name="options">The options controlling how the fixed-length document is read.</param>
        /// <exception cref="ArgumentNullException">The stream is null.</exception>
        /// <exception cref="ArgumentNullException">The schema is null.</exception>
        public FixedLengthReader( Stream stream, FixedLengthSchema schema, FixedLengthOptions? options = null, Encoding? encoding = null )
            : this( StreamText.Over( stream, encoding ), schema, options, true )
        {
        }

        /// <summary>
        ///     Initialises a new FixedLengthReader over a stream, choosing the schema per record.
        /// </summary>
        /// <param name="stream">A stream over the fixed-length document.</param>
        /// <param name="encoding">The encoding to read the stream as, or null for UTF-8.</param>
        /// <remarks>
        ///     A byte order mark is honoured whatever encoding is asked for, and taken off the text rather than
        ///     left to become part of the first value. The stream is left open: a reader does not own what it was
        ///     handed.
        /// </remarks>
        /// <param name="schemaSelector">The schema selector configured to determine the schema dynamically.</param>
        /// <param name="options">The options controlling how the fixed-length document is read.</param>
        /// <exception cref="ArgumentNullException">The stream is null.</exception>
        /// <exception cref="ArgumentNullException">The schema selector is null.</exception>
        public FixedLengthReader( Stream stream, FixedLengthSchemaSelector schemaSelector, FixedLengthOptions? options = null, Encoding? encoding = null )
            : this( StreamText.Over( stream, encoding ), null, options, false )
        {
            this.schemaSelector = schemaSelector ?? throw new ArgumentNullException( nameof( schemaSelector ) );
        }

        private FixedLengthReader( TextReader reader, FixedLengthSchema? schema, FixedLengthOptions? options = null, bool hasSchema = true )
        {
            ArgumentNullException.ThrowIfNull( reader );
            if (hasSchema && schema is null)
            {
                throw new ArgumentNullException( nameof( schema ) );
            }
            this.options = options is null ? new FixedLengthOptions() : options.Clone();
            this.schema = schema;
            parser = new FixedLengthRecordParser( reader, this.schema, this.options );
        }

        /// <summary>
        ///     Raised when a record is read from the source file, before it is partitioned.
        /// </summary>
        public event EventHandler<FixedLengthRecordReadEventArgs>? RecordRead;

        /// <summary>
        ///     Raised after a record is partitioned, before it is parsed.
        /// </summary>
        public event EventHandler<FixedLengthRecordPartitionedEventArgs>? RecordPartitioned;

        /// <summary>
        ///     Raised after a record is parsed.
        /// </summary>
        public event EventHandler<FixedLengthRecordParsedEventArgs>? RecordParsed;

        private EventHandler<IRecordParsedEventArgs>? recordParsedUntyped;

        event EventHandler<IRecordParsedEventArgs>? IReader.RecordParsed
        {
            // Kept apart from the typed event. EventHandler<T> is contravariant, so an interface handler converts to
            // the typed delegate type, but Delegate.Combine refuses to join delegates of two runtime types once both
            // kinds are subscribed. A list of its own lets each be added and removed as itself.
            add => recordParsedUntyped += value;
            remove => recordParsedUntyped -= value;
        }

        /// <summary>
        ///     Raised when an error occurs while processing a record.
        /// </summary>
        public event EventHandler<RecordErrorEventArgs>? RecordError;

        /// <summary>
        ///     Raised when an error occurs while processing a column.
        /// </summary>
        public event EventHandler<ColumnErrorEventArgs>? ColumnError;

        IOptions IReader.Options => options;

        /// <summary>
        ///     Gets the schema being used by the parser.
        /// </summary>
        /// <returns>The schema being used by the parser.</returns>
        public FixedLengthSchema? GetSchema()
        {
            return schema;
        }

        ISchema? IReader.GetSchema()
        {
            return GetSchema();
        }

        /// <summary>
        ///     Gets the schema being used by the parser.
        /// </summary>
        /// <returns>The schema being used by the parser.</returns>
        public Task<FixedLengthSchema?> GetSchemaAsync()
        {
            return GetSchemaAsync( CancellationToken.None );
        }

        /// <summary>
        ///     Gets the schema being used by the parser.
        /// </summary>
        /// <param name="cancellationToken">The token to observe while waiting for the operation to complete.</param>
        /// <returns>The schema being used by the parser.</returns>
        public Task<FixedLengthSchema?> GetSchemaAsync( CancellationToken cancellationToken )
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult( schema );
        }

        Task<ISchema?> IReader.GetSchemaAsync()
        {
            return Task.FromResult<ISchema?>( schema );
        }

        Task<ISchema?> IReader.GetSchemaAsync( CancellationToken cancellationToken )
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<ISchema?>( schema );
        }

        /// <summary>
        ///     Reads the next record from the file.
        /// </summary>
        /// <returns>True if the next record was parsed; otherwise, false if all files are read.</returns>
        public bool Read()
        {
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            recordContext = null;
            HandleHeader();
            try
            {
                values = ParsePartitions();
                if (values is null)
                {
                    return false;
                }

                ++logicalRecordNumber;
                return true;
            }
            catch (FlatFileException)
            {
                hasError = true;
                throw;
            }
        }

        private void HandleHeader()
        {
            if (physicalRecordNumber == 0 && options.IsFirstRecordHeader)
            {
                SkipInternal();
            }
        }

        private object?[]? ParsePartitions()
        {
            while (!endOfFile)
            {
                var record = ReadNextRecord();
                var currentValues = ProcessRecord( record );
                if (currentValues is not null)
                {
                    return currentValues;
                }
            }
            return null;
        }


        // One array of parsed values for the whole read. Every slot is written for every record, and the only
        // caller that may keep it is a parsed record handler, which is given one of its own instead.
        private object?[] parsedValues = [];

        private object?[] GetParsedValues( ISchema currentSchema )
        {
            var count = currentSchema.ColumnDefinitions.PhysicalCount;
            if (RecordParsed is not null || recordParsedUntyped is not null)
            {
                return new object?[count];
            }
            if (parsedValues.Length != count)
            {
                parsedValues = new object?[count];
            }
            return parsedValues;
        }

        // A typed reader installs this to take the record onto an entity itself, which is the only way a value
        // reaches a property without being boxed on the way. It is used only where nothing else needs the parsed
        // values: no handler for the parsed record, and no values already made strings of for a partitioned record
        // handler.
        internal IEntityAssembler? Assembler { get; set; }

        private bool valuesAreParsed;

        private FixedLengthSchema? recordSchema;

        /// <summary>
        ///     Parses the values the assembler took instead, for a caller that asks the reader for them anyway.
        ///     Only a caller holding this reader can get here, because a type mapper makes its own; a column on that
        ///     path carries no parsing hooks, so reading its value a second time changes nothing.
        /// </summary>
        private void EnsureValuesParsed()
        {
            if (valuesAreParsed || recordSchema is null || currentRecord is null || recordContext is not FixedLengthRecordContext context)
            {
                return;
            }
            var raw = new RawRecord( currentRecord, default, valueRanges.AsSpan( 0, valueCount ) );
            values = recordSchema.ParseValues( context, raw, GetParsedValues( recordSchema ) );
            valuesAreParsed = true;
        }

        private ExecutionContextCache<FixedLengthSchema, FixedLengthExecutionContext>? executionContexts;

        /// <summary>
        ///     Whether one context instance can serve every record of this read.
        /// </summary>
        /// <param name="currentSchema">The schema chosen for the record.</param>
        /// <returns>True if nothing sees the context for an ordinary record.</returns>
        /// <remarks>
        ///     A handler for a record error or a column error is not asked about. It sees a context only when a
        ///     record or a value is bad, which is rare, so the reader shares the instance and retires it as soon
        ///     as it hands it over. A handler for a read record is given a context of its own, built before this
        ///     one exists.
        /// </remarks>
        private bool CanShareContext( FixedLengthSchema currentSchema )
        {
            return !Assembler!.HandsOutContext && !currentSchema.NeedsColumnContext();
        }

        private FixedLengthRecordContext SharedContext( FixedLengthSchema currentSchema, string record )
        {
            if (sharedContext is not null && sharedContext.WasSeen)
            {
                // A column error handler has been given this one, and may have kept it.
                sharedContext = null;
            }
            var executionContext = (executionContexts ??= new ExecutionContextCache<FixedLengthSchema, FixedLengthExecutionContext>( s => new FixedLengthExecutionContext( s!, options.Clone() ) )).Get( currentSchema );
            sharedContext ??= new FixedLengthRecordContext( executionContext );
            sharedContext.Reuse( executionContext, physicalRecordNumber, logicalRecordNumber, record, this );
            return sharedContext;
        }

        // Retired as soon as it is given to anything that can keep it, so what is handed out is never
        // written to again.
        private FixedLengthRecordContext? sharedContext;

        private FixedLengthRecordContext NewRecordContext( FixedLengthSchema currentSchema, string record, bool hasPartitions, string[]? currentValues )
        {
            var executionContext = (executionContexts ??= new ExecutionContextCache<FixedLengthSchema, FixedLengthExecutionContext>( s => new FixedLengthExecutionContext( s!, options.Clone() ) )).Get( currentSchema );
            var currentContext = new FixedLengthRecordContext( executionContext )
            {
                PhysicalRecordNumber = physicalRecordNumber,
                LogicalRecordNumber = logicalRecordNumber,
                Record = record,
                Values = currentValues
            };
            if (currentValues is null && hasPartitions)
            {
                // Nothing has asked for the values as strings, so the context is pointed at the reader and copies
                // them out of the record only if a handler or an error reaches for them while it is still current.
                currentContext.SetValueSource( this );
            }
            return currentContext;
        }

        /// <summary>
        ///     Reads the next record from the file.
        /// </summary>
        /// <returns>True if the next record was parsed; otherwise, false if all files are read.</returns>
        public ValueTask<bool> ReadAsync()
        {
            return ReadAsync( CancellationToken.None );
        }

        /// <summary>
        ///     Reads the next record from the file.
        /// </summary>
        /// <param name="cancellationToken">The token to observe while waiting for the operation to complete.</param>
        /// <returns>True if the next record was parsed; otherwise, false if all files are read.</returns>
        public async ValueTask<bool> ReadAsync( CancellationToken cancellationToken )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            recordContext = null;
            await HandleHeaderAsync( cancellationToken ).ConfigureAwait( false );
            try
            {
                values = await ParsePartitionsAsync( cancellationToken ).ConfigureAwait( false );
                if (values is null)
                {
                    return false;
                }

                ++logicalRecordNumber;
                return true;
            }
            catch (FlatFileException)
            {
                hasError = true;
                throw;
            }
        }

        private async Task HandleHeaderAsync( CancellationToken cancellationToken = default )
        {
            if (physicalRecordNumber == 0 && options.IsFirstRecordHeader)
            {
                await SkipAsyncInternal( cancellationToken ).ConfigureAwait( false );
            }
        }

        private async Task<object?[]?> ParsePartitionsAsync( CancellationToken cancellationToken = default )
        {
            while (!endOfFile)
            {
                var record = await ReadNextRecordAsync( cancellationToken ).ConfigureAwait( false );
                var currentValues = ProcessRecord( record );
                if (currentValues is not null)
                {
                    return currentValues;
                }
            }
            return null;
        }

        private object?[]? ProcessRecord( string? record )
        {
            if (record is null || IsSkipped( record ))
            {
                return null;
            }
            var currentSchema = GetSchema( record );
            if (currentSchema is null)
            {
                return null;
            }
            if (!PartitionRecord( currentSchema, record ))
            {
                return null;
            }
            // A handler for the partitioned record is given the raw values as an array it can write into, and what it
            // leaves there is what gets parsed, so the values are copied out of the record whenever one is listening.
            string[]? rawValues = null;
            if (RecordPartitioned is not null)
            {
                rawValues = ValueRange.Materialise( record, string.Empty, valueRanges.AsSpan( 0, valueCount ) );
                if (IsSkipped( currentSchema, record, rawValues ))
                {
                    return null;
                }
            }
            recordSchema = currentSchema;
            valuesAreParsed = true;
            if (Assembler is not null && rawValues is null && RecordParsed is null && recordParsedUntyped is null)
            {
                // Nothing here needs the values as objects, so they go straight onto the entity instead.
                // The context is the only object this path allocates for each record, so one instance serves
                // the whole read where nothing can see it.
                var assembling = CanShareContext( currentSchema )
                    ? SharedContext( currentSchema, record )
                    : NewRecordContext( currentSchema, record, true, null );
                recordContext = assembling;
                if (!Assemble( assembling, currentSchema, record ))
                {
                    return null;
                }
                valuesAreParsed = false;
                return parsedValues;
            }
            var currentValues = ParseValues( currentSchema, record, rawValues );
            if (currentValues is null)
            {
                return null;
            }
            var metadata = NewRecordContext( currentSchema, record, true, rawValues );
            recordContext = metadata;
            if (RecordParsed is not null || recordParsedUntyped is not null)
            {
                var parsedArgs = new FixedLengthRecordParsedEventArgs( metadata, currentValues );
                RecordParsed?.Invoke( this, parsedArgs );
                recordParsedUntyped?.Invoke( this, parsedArgs );
            }
            return currentValues;
        }

        private bool IsSkipped( string record )
        {
            if (RecordRead is null)
            {
                return false;
            }
            var e = new FixedLengthRecordReadEventArgs( GetMetadata( null, record ), record );
            RecordRead( this, e );
            return e.IsSkipped;
        }

        private bool IsSkipped( FixedLengthSchema currentSchema, string record, string[] currentValues )
        {
            if (RecordPartitioned is null)
            {
                return false;
            }
            var metadata = NewRecordContext( currentSchema, record, false, currentValues );
            var e = new FixedLengthRecordPartitionedEventArgs( metadata, currentValues );
            RecordPartitioned( this, e );
            return e.IsSkipped;
        }

        private bool Assemble( FixedLengthRecordContext metadata, FixedLengthSchema currentSchema, string record )
        {
            try
            {
                metadata.ColumnError += ColumnError;
                var raw = new RawRecord( record, default, valueRanges.AsSpan( 0, valueCount ) );
                Assembler!.Assemble( metadata, currentSchema, raw );
                return true;
            }
            catch (FlatFileException exception)
            {
                ProcessError( new RecordProcessingException( metadata, Resources.InvalidRecordConversion, exception ) );
                return false;
            }
        }

        private object?[]? ParseValues( FixedLengthSchema currentSchema, string record, string[]? rawValues )
        {
            var metadata = NewRecordContext( currentSchema, record, true, rawValues );
            metadata.ColumnError += ColumnError;
            try
            {
                var destination = GetParsedValues( currentSchema );
                return rawValues is null
                    ? currentSchema.ParseValues( metadata, new RawRecord( record, default, valueRanges.AsSpan( 0, valueCount ) ), destination )
                    : currentSchema.ParseValues( metadata, rawValues, destination );
            }
            catch (FlatFileException exception)
            {
                ProcessError( new RecordProcessingException( metadata, Resources.InvalidRecordConversion, exception ) );
                return null;
            }
        }

        /// <summary>
        ///     Skips the next record from the file.
        /// </summary>
        /// <returns>True if the next record was skipped; otherwise, false if all records are read.</returns>
        /// <remarks>The previously parsed values remain available.</remarks>
        public bool Skip()
        {
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            HandleHeader();
            return SkipInternal();
        }

        private bool SkipInternal()
        {
            var record = ReadNextRecord();
            return record is not null;
        }

        /// <summary>
        ///     Skips the next record from the file.
        /// </summary>
        /// <returns>True if the next record was skipped; otherwise, false if all records are read.</returns>
        /// <remarks>The previously parsed values remain available.</remarks>
        public ValueTask<bool> SkipAsync()
        {
            return SkipAsync( CancellationToken.None );
        }

        /// <summary>
        ///     Skips the next record from the file.
        /// </summary>
        /// <param name="cancellationToken">The token to observe while waiting for the operation to complete.</param>
        /// <returns>True if the next record was skipped; otherwise, false if all records are read.</returns>
        /// <remarks>The previously parsed values remain available.</remarks>
        public async ValueTask<bool> SkipAsync( CancellationToken cancellationToken )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            await HandleHeaderAsync( cancellationToken ).ConfigureAwait( false );
            return await SkipAsyncInternal( cancellationToken ).ConfigureAwait( false );
        }

        private async ValueTask<bool> SkipAsyncInternal( CancellationToken cancellationToken = default )
        {
            var record = await ReadNextRecordAsync( cancellationToken ).ConfigureAwait( false );
            return record is not null;
        }

        /// <summary>
        ///     Finds where each raw value sits within the record, one per window, without copying any of them out of
        ///     it, into the set of ranges the reader keeps for whichever record it is on. With a ragged right the last column runs from its offset to the end of the record, however long or
        ///     short that is, a window the record ends inside takes the characters that are there, and a window past
        ///     the end of the record is empty. Otherwise a record shorter than the schema is refused, and a longer one
        ///     when the options say so.
        /// </summary>
        private bool PartitionRecord( FixedLengthSchema currentSchema, string record )
        {
            // A ragged-right file answers both questions by itself: the last column runs to the end of the record,
            // so no record is too long, and one that ends earlier is read as far as it goes.
            var isPadded = options.IsRaggedRight || options.ShortRecordHandling == ShortRecordHandling.Pad;
            var isLongRefused = !options.IsRaggedRight && options.LongRecordHandling == LongRecordHandling.Refuse;
            var isShort = record.Length < currentSchema.TotalWidth;
            var isLong = record.Length > currentSchema.TotalWidth;
            var lengthError = isShort && !isPadded ? Resources.FixedLengthRecordTooShort
                : isLong && isLongRefused ? Resources.FixedLengthRecordTooLong
                : null;
            if (lengthError is not null)
            {
                var metadata = NewRecordContext( currentSchema, record, false, null );
                ProcessError( new RecordProcessingException( metadata, lengthError ) );
                return false;
            }
            var windows = currentSchema.Windows;
            valueCount = currentSchema.ColumnDefinitions.Count - currentSchema.ColumnDefinitions.MetadataCount;
            if (valueRanges.Length < valueCount)
            {
                valueRanges = new ValueRange[valueCount];
            }
            currentRecord = record;
            // The ragged column is the last window unless a trailing column follows it and already runs to the end.
            var raggedIndex = options.IsRaggedRight && windows.Count == currentSchema.ColumnDefinitions.Count ? windows.Count - 1 : -1;
            var offset = 0;
            for (int valueIndex = 0, columnIndex = 0; valueIndex != valueCount; ++columnIndex)
            {
                var definition = currentSchema.ColumnDefinitions[columnIndex];
                if (definition is IMetadataColumn)
                {
                    continue;
                }
                var window = columnIndex < windows.Count ? windows[columnIndex] : null;
                // A window the record never reaches starts at its end, so that its value is empty rather than out of
                // the record altogether.
                var start = offset < record.Length ? offset : record.Length;
                var available = record.Length - start;
                var runsToTheEnd = window is null || columnIndex == raggedIndex;
                var length = runsToTheEnd || available < window!.Width ? available : window.Width;
                if (window is not null)
                {
                    if (!definition.IsComplex)
                    {
                        var fillCharacter = window.FillCharacter ?? options.FillCharacter;
                        var value = record.AsSpan( start, length );
                        if ((window.Alignment ?? options.Alignment) == FixedAlignment.LeftAligned)
                        {
                            length = value.TrimEnd( fillCharacter ).Length;
                        }
                        else
                        {
                            var trimmed = value.TrimStart( fillCharacter );
                            start += length - trimmed.Length;
                            length = trimmed.Length;
                        }
                    }
                    offset += window.Width;
                }
                valueRanges[valueIndex] = new ValueRange( start, length );
                ++valueIndex;
            }
            return true;
        }

        private FixedLengthSchema? GetSchema( string record )
        {
            if (schemaSelector is null)
            {
                return schema;
            }
            var currentSchema = schemaSelector.GetSchema( record, out var isSkipped );
            if (currentSchema is not null)
            {
                return currentSchema;
            }
            if (isSkipped)
            {
                // A predicate asked for this record to be passed over, which is not the same as nothing
                // matching it. The record is dropped without being reported.
                return null;
            }
            var currentContext = GetMetadata( null, record );
            ProcessError( new RecordProcessingException( currentContext, Resources.MissingMatcher ) );
            return null;
        }

        private string? ReadNextRecord()
        {
            while (true)
            {
                // Everything the last record's context could report goes with the record the reader is leaving.
                ++generation;
                if (parser.IsEndOfStream())
                {
                    endOfFile = true;
                    return null;
                }
                var record = parser.ReadRecord();
                ++physicalRecordNumber;
                // Passed over before the record is partitioned into its windows, so a comment need not be as wide
                // as a record and a blank line need not be padded to one.
                if (!PassedOverRecord.Matches( options, record ))
                {
                    return record;
                }
            }
        }

        private async Task<string?> ReadNextRecordAsync( CancellationToken cancellationToken = default )
        {
            while (true)
            {
                ++generation;
                if (await parser.IsEndOfStreamAsync( cancellationToken ).ConfigureAwait( false ))
                {
                    endOfFile = true;
                    return null;
                }
                var record = await parser.ReadRecordAsync( cancellationToken ).ConfigureAwait( false );
                ++physicalRecordNumber;
                if (!PassedOverRecord.Matches( options, record ))
                {
                    return record;
                }
            }
        }

        private void ProcessError( RecordProcessingException exception )
        {
            // The exception carries the record context out of the library, to a handler or to the caller, so the
            // shared instance is retired. The next record gets a new one and the one handed out is never written
            // to again.
            sharedContext = null;
            if (RecordError is null)
            {
                throw exception;
            }
            var args = new RecordErrorEventArgs( exception );
            RecordError( this, args );
            if (args.IsHandled)
            {
                return;
            }
            throw exception;
        }

        /// <summary>
        ///     Gets the values for the current record.
        /// </summary>
        /// <returns>The values of the current record.</returns>
        public object?[] GetValues()
        {
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            if (physicalRecordNumber == 0)
            {
                throw new InvalidOperationException( Resources.ReadNotCalled );
            }
            if (endOfFile || values is null)
            {
                throw new InvalidOperationException( Resources.NoMoreRecords );
            }
            EnsureValuesParsed();
            var copy = new object[values.Length];
            Array.Copy( values, copy, values.Length );
            return copy;
        }


        IEntityAssembler? IReaderWithMetadata.Assembler
        {
            get => Assembler;
            set => Assembler = value;
        }

        object?[] IReaderWithMetadata.GetCurrentValues()
        {
            if (hasError)
            {
                throw new InvalidOperationException( Resources.ReadingWithErrors );
            }
            if (physicalRecordNumber == 0)
            {
                throw new InvalidOperationException( Resources.ReadNotCalled );
            }
            if (endOfFile || values is null)
            {
                throw new InvalidOperationException( Resources.NoMoreRecords );
            }
            EnsureValuesParsed();
            return values;
        }

        private ExecutionContextCache<FixedLengthSchema, GenericExecutionContext>? metadataExecutionContexts;

        private IRecordContext GetMetadata( FixedLengthSchema? currentSchema, string? record )
        {
            if (recordContext is not null)
            {
                return recordContext;
            }
            var executionContext = (metadataExecutionContexts ??= new ExecutionContextCache<FixedLengthSchema, GenericExecutionContext>( s => new GenericExecutionContext( s, options.Clone() ) )).Get( currentSchema );
            var currentContext = new GenericRecordContext( executionContext )
            {
                PhysicalRecordNumber = physicalRecordNumber,
                LogicalRecordNumber = logicalRecordNumber,
                Record = record
            };
            return currentContext;
        }

        IRecordContext IReaderWithMetadata.GetMetadata()
        {
            return GetMetadata( null, null );
        }
    }
}
