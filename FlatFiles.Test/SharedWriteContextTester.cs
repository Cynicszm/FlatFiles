using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatFiles.TypeMapping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlatFiles.Test
{
    /// <summary>
    ///     A write from an entity does not get a record context of its own, if nothing sees that context.
    /// </summary>
    /// <remarks>
    ///     Measured by slope, thirteen delimited columns: 72.0 bytes a record became 0.0. A hand-written loop
    ///     that formats into one buffer and keeps that buffer costs the same. The figure was the same with one
    ///     column as with thirteen. So it was one object for each record.
    ///     <para>
    ///         Nothing outside the library can see the sharing on a record that writes cleanly. That is the
    ///         point of it. `IWriterWithMetadata.GetMetadata` builds a context of its own, and does not return
    ///         this one. So the test for the sharing counts bytes. The other tests use what does see a context.
    ///     </para>
    ///     <para>
    ///         A column that fails here is a plain `Int32Column` with an output format that it cannot use. A
    ///         hook, or a column from outside the library, stops the sharing. The tests would then pass without
    ///         testing anything.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class SharedWriteContextTester
    {
        private const int Records = 200;

        private static DelimitedOptions Options()
        {
            return new DelimitedOptions { RecordSeparator = "\n" };
        }

        private static IDelimitedTypeMapper<Row> Mapper()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            mapper.Property( x => x.First );
            mapper.Property( x => x.Second );
            return mapper;
        }

        private static Row[] Rows( int count )
        {
            return Enumerable.Range( 1, count ).Select( i => new Row { First = i, Second = i } ).ToArray();
        }

        /// <summary>Makes a plain library column fail for every record, without asking for a context.</summary>
        private static void BreakTheSecondColumn( IDelimitedTypeMapper<Row> mapper )
        {
            ( (Int32Column) mapper.GetSchema().ColumnDefinitions[1] ).OutputFormat = "Z";
        }

        private static long BytesToWrite( ITypedWriter<Row> typed, Row[] rows )
        {
            foreach (var row in rows)
            {
                typed.Write( row );
            }
            // This thread only. A process-wide count would include what another test allocates at the same
            // time.
            var before = GC.GetAllocatedBytesForCurrentThread();
            foreach (var row in rows)
            {
                typed.Write( row );
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        /// <summary>
        ///     This is the change. Before it, the write allocated a 72 byte context for every record. So this
        ///     test fails with about 14,400 bytes.
        /// </summary>
        [TestMethod]
        public void TestWritingRecords_AllocatesAlmostNothingForEachRecord()
        {
            var typed = Mapper().GetWriter( TextWriter.Null, Options() );

            var allocated = BytesToWrite( typed, Rows( Records ) );

            Assert.IsLessThan( Records * 36, allocated,
                $"{allocated} bytes for {Records} records is a context for each one" );
        }

        /// <summary>A handler that is never called does not stop the context being shared.</summary>
        [TestMethod]
        public void TestAHandlerAndNoErrors_StillAllocatesAlmostNothing()
        {
            var typed = Mapper().GetWriter( TextWriter.Null, Options() );
            typed.Writer.RecordError += ( _, e ) => e.IsHandled = true;
            typed.Writer.ColumnError += ( _, e ) => e.IsHandled = true;

            var allocated = BytesToWrite( typed, Rows( Records ) );

            Assert.IsLessThan( Records * 36, allocated,
                $"{allocated} bytes for {Records} records: a handler that saw nothing cost the write its sharing" );
        }

        /// <summary>
        ///     A handler for a column error can keep the context. So the writer stops using the instance it
        ///     gave away. Every record fails here. So every record must bring a context of its own.
        /// </summary>
        [TestMethod]
        public void TestAColumnErrorHandler_KeepsAContextThatIsNotWrittenToAgain()
        {
            var mapper = Mapper();
            BreakTheSecondColumn( mapper );
            var typed = mapper.GetWriter( new StringWriter(), Options() );
            var contexts = new List<IRecordContext>();
            typed.Writer.ColumnError += ( _, e ) =>
            {
                contexts.Add( e.ColumnContext!.RecordContext );
                e.IsHandled = true;
                e.Substitution = "?";
            };

            foreach (var row in Rows( 3 ))
            {
                typed.Write( row );
            }

            Assert.HasCount( 3, contexts );
            CollectionAssert.AreEqual( new[] { 0, 1, 2 },
                contexts.Select( c => c.PhysicalRecordNumber ).ToArray(),
                "a kept context no longer reports the record it was given for" );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
            Assert.AreNotSame( contexts[1], contexts[2], "two records shared one context" );
        }

        /// <summary>
        ///     A column error that no handler takes leaves the library as a ColumnProcessingException. That
        ///     exception carries the record context. This writer continues to write afterwards. So a caller can
        ///     catch the exception, keep the context and write more records. What it kept must still report its
        ///     own record.
        /// </summary>
        [TestMethod]
        public void TestAThrownColumnError_KeepsAContextThatIsNotWrittenToAgain()
        {
            var mapper = Mapper();
            BreakTheSecondColumn( mapper );
            var typed = mapper.GetWriter( new StringWriter(), Options() );

            var thrown = Assert.ThrowsExactly<ColumnProcessingException>( () => typed.Write( new Row() ) );
            var kept = thrown.ColumnContext!.RecordContext;

            ( (Int32Column) mapper.GetSchema().ColumnDefinitions[1] ).OutputFormat = null;
            typed.Write( new Row() );
            typed.Write( new Row() );

            Assert.AreEqual( 0, kept.PhysicalRecordNumber, "the writer wrote a later record into a kept context" );
        }

        /// <summary>
        ///     A column with a formatting hook receives a column context. That column context holds the record
        ///     context. So the write does not share.
        /// </summary>
        /// <remarks>
        ///     The test attaches the hook before it builds the writer. The test below attaches one after.
        /// </remarks>
        [TestMethod]
        public void TestAFormattingHook_GetsANewContextForEachRecord()
        {
            var mapper = Mapper();
            var contexts = new List<IRecordContext>();
            mapper.GetSchema().ColumnDefinitions[1].OnFormatted = ( context, value ) =>
            {
                contexts.Add( context!.RecordContext );
                return value;
            };
            var typed = mapper.GetWriter( new StringWriter(), Options() );

            foreach (var row in Rows( 2 ))
            {
                typed.Write( row );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
        }

        /// <summary>
        ///     A hook attached after the writer is built still runs, and still stops the sharing. The mapper
        ///     chooses a getter once, so the column has to ask for each value whether a hook has reached it.
        /// </summary>
        [TestMethod]
        public void TestAFormattingHookAttachedAfterTheWriterIsBuilt_RunsAndGetsANewContext()
        {
            var mapper = Mapper();
            var stringWriter = new StringWriter();
            var typed = mapper.GetWriter( stringWriter, Options() );
            typed.Write( new Row { First = 1, Second = 1 } );

            var contexts = new List<IRecordContext>();
            mapper.GetSchema().ColumnDefinitions[1].OnFormatted = ( context, value ) =>
            {
                contexts.Add( context!.RecordContext );
                return value + "!";
            };
            typed.Write( new Row { First = 2, Second = 2 } );
            typed.Write( new Row { First = 3, Second = 3 } );

            Assert.AreEqual( "1,1\n2,2!\n3,3!\n", stringWriter.ToString(),
                "the hook never ran" );
            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context after the hook" );
        }

        /// <summary>
        ///     A custom mapping that writes a column receives a column context for any column. So the record
        ///     context behind it must be new for every record.
        /// </summary>
        [TestMethod]
        public void TestACustomMappingThatWritesAColumn_GetsANewContextForEachRecord()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext?>();
            mapper.Property( x => x.First );
            mapper.CustomMapping( new Int32Column( "Second" ) )
                .WithWriter( ( IColumnContext? context, Row row ) =>
                {
                    contexts.Add( context?.RecordContext );
                    return row.Second;
                } );

            var typed = mapper.GetWriter( new StringWriter(), Options() );
            foreach (var row in Rows( 2 ))
            {
                typed.Write( row );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "a custom writer was handed the shared context" );
        }

        /// <summary>
        ///     A metadata column reports that it needs a context. So the write does not share. A custom mapping
        ///     is the only way to reach a metadata column, and that mapping stops the sharing by itself. So this
        ///     test covers the pair, and not the schema condition alone.
        /// </summary>
        [TestMethod]
        public void TestAMetadataColumn_GetsANewContextForEachRecord()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext?>();
            mapper.Property( x => x.First );
            mapper.CustomMapping( new RecordNumberColumn( "rn" ) )
                .WithWriter( ( IColumnContext? context, Row _, object?[] _ ) =>
                {
                    contexts.Add( context?.RecordContext );
                } );

            var typed = mapper.GetWriter( new StringWriter(), Options() );
            foreach (var row in Rows( 2 ))
            {
                typed.Write( row );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
        }

        /// <summary>
        ///     A record error reaches a handler. What that handler keeps must still report its own record. The
        ///     test adds a column to the schema that the writer holds. The getter count then stops matching.
        /// </summary>
        [TestMethod]
        public void TestARecordErrorHandler_KeepsAContextThatIsNotWrittenToAgain()
        {
            var typed = Mapper().GetWriter( new StringWriter(), Options() );
            var contexts = new List<IRecordContext>();
            typed.Writer.RecordError += ( _, e ) =>
            {
                contexts.Add( e.RecordContext );
                e.IsHandled = true;
            };

            typed.Write( new Row() );
            ( (DelimitedSchema) typed.Writer.GetSchema()! ).AddColumn( new StringColumn( "third" ) );
            typed.Write( new Row() );
            typed.Write( new Row() );

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
            // A record error that a handler takes does not advance the count, so both report the same record.
            CollectionAssert.AreEqual( new[] { 1, 1 },
                contexts.Select( c => c.PhysicalRecordNumber ).ToArray() );
        }

        public class Row
        {
            public int First { get; set; }

            public int Second { get; set; }
        }
    }
}
