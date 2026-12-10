using System;

namespace FlatFiles
{
    internal sealed class DelimitedRecordContext( DelimitedExecutionContext executionContext ) : IDelimitedRecordContext, IRecoverableRecordContext
    {
        private IRawValueSource? source;

        private int generation;

        public event EventHandler<ColumnErrorEventArgs>? ColumnError;

        public DelimitedExecutionContext ExecutionContext { get; set; } = executionContext;

        public int PhysicalRecordNumber { get; set; }

        public int LogicalRecordNumber { get; set; }

        public string? Record { get; set; }

        /// <summary>
        ///     The raw values of the record. They are copied out of the characters they were read from the first
        ///     time anything asks for them, and only while the reader is still on this record: a context kept past
        ///     that reports null, because those characters are gone.
        /// </summary>
        public string[]? Values
        {
            get => field ??= source is not null && source.Generation == generation ? source.MaterialiseValues() : null;
            set => field = value;
        }

        /// <summary>
        ///     Writes every field for the next record, so that one instance can serve a whole read.
        /// </summary>
        /// <param name="currentExecutionContext">The execution context for the record's schema.</param>
        /// <param name="physicalRecordNumber">Where the record is in the file.</param>
        /// <param name="logicalRecordNumber">Where the record is among the records that are read.</param>
        /// <param name="record">The record's text, or null if the reader did not keep it.</param>
        /// <param name="currentSource">The reader, which answers for the record it is on.</param>
        /// <remarks>
        ///     The reader calls this only when nothing sees the context for an ordinary record: no column of
        ///     the schema asks for a column context, and the mapping has no custom reader. An error handler sees
        ///     one only when a record or a value is bad, and the reader retires the instance as soon as it hands
        ///     one over. See DelimitedReader.CanShareContext.
        /// </remarks>
        public void Reuse( DelimitedExecutionContext currentExecutionContext, int physicalRecordNumber,
            int logicalRecordNumber, string? record, IRawValueSource currentSource )
        {
            ExecutionContext = currentExecutionContext;
            WasSeen = false;
            ColumnError = null;
            PhysicalRecordNumber = physicalRecordNumber;
            LogicalRecordNumber = logicalRecordNumber;
            Record = record;
            Values = null;
            SetValueSource( currentSource );
        }

        /// <summary>
        ///     Records where the raw values can be had from, so that they are copied out only if something asks.
        /// </summary>
        /// <param name="currentSource">The reader, which answers for the record it is on.</param>
        public void SetValueSource( IRawValueSource currentSource )
        {
            source = currentSource;
            generation = currentSource.Generation;
        }

        IDelimitedExecutionContext IDelimitedRecordContext.ExecutionContext => ExecutionContext;

        IExecutionContext IRecordContext.ExecutionContext => ExecutionContext;

        public bool HasHandler => ColumnError is not null;

        /// <summary>
        ///     Whether code outside the library has been given this context. The reader stops writing a context
        ///     for the next record into an instance that something may have kept.
        /// </summary>
        public bool WasSeen { get; private set; }

        public void ProcessError( object sender, ColumnErrorEventArgs e )
        {
            if (ColumnError is null)
            {
                return;
            }
            WasSeen = true;
            ColumnError( sender, e );
        }
    }
}
