using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatFiles.TypeMapping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlatFiles.Test
{
    /// <summary>
    ///     A record that goes straight onto an entity does not get a context of its own, if nothing can see that
    ///     context. One instance then serves the whole read.
    /// </summary>
    /// <remarks>
    ///     The context was the only object that path allocated for each record, and it is 72 bytes. A read of
    ///     thirteen columns allocated 600 bytes a record against a floor of 528, and the 72 was the same with one
    ///     column as with thirteen.
    ///     <para>
    ///         The tests below are about what must not change. A caller that can keep the context must still get
    ///         a new one for every record. The reader decides this for each record, not once, because a hook, a
    ///         null formatter or a default value can be attached to a column between two records.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class SharedRecordContextTester
    {
        private const string TwoRecords = "1,2,3\r\n4,5,6\r\n";

        private static DelimitedOptions Options()
        {
            return new DelimitedOptions { RecordSeparator = "\r\n" };
        }

        private static IDelimitedTypeMapper<Row> Mapper()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            mapper.Property( x => x.First );
            mapper.Property( x => x.Middle );
            mapper.Property( x => x.Last );
            return mapper;
        }

        /// <summary>
        ///     A reader that reads onto an entity, built so the test can reach the record context. The reader and
        ///     the assembler are given the same schema, so a hook the test attaches to a column is the hook the
        ///     assembler reaches.
        /// </summary>
        private static (DelimitedReader Reader, DelimitedSchema Schema) Assembled( string text )
        {
            var mapper = Mapper();
            var schema = mapper.GetSchema();
            var reader = new DelimitedReader( new StringReader( text ), schema, Options() );
            reader.Assembler = ( (IMapperSource<Row>) mapper ).GetMapper().GetAssembler();
            return (reader, schema);
        }

        /// <summary>This is the change. It fails before it, when every record built its own context.</summary>
        [TestMethod]
        public void TestAssembledRecords_ShareOneContext()
        {
            var reader = Assembled( TwoRecords ).Reader;
            var contexts = new List<IRecordContext>();

            while (reader.Read())
            {
                contexts.Add( ( (IReaderWithMetadata) reader ).GetMetadata() );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreSame( contexts[0], contexts[1], "each record still built a context of its own" );
        }

        /// <summary>The shared context still reports the record it is on.</summary>
        [TestMethod]
        public void TestTheSharedContext_ReportsEachRecord()
        {
            var reader = Assembled( TwoRecords ).Reader;
            var numbers = new List<int>();

            while (reader.Read())
            {
                numbers.Add( ( (IReaderWithMetadata) reader ).GetMetadata().PhysicalRecordNumber );
            }

            CollectionAssert.AreEqual( new[] { 1, 2 }, numbers );
        }

        /// <summary>
        ///     A handler for a record error can keep the context, so the reader stops using the instance it gave
        ///     away. The records here are bad, good, good, bad, so the two the handler keeps are one and four.
        /// </summary>
        [TestMethod]
        public void TestARecordErrorHandler_KeepsAContextThatIsNotWrittenToAgain()
        {
            var reader = Assembled( "x,2,3\r\n4,5,6\r\n7,8,9\r\na,11,12\r\n" ).Reader;
            var contexts = new List<IRecordContext>();
            reader.RecordError += ( _, e ) =>
            {
                contexts.Add( e.RecordContext );
                e.IsHandled = true;
            };

            while (reader.Read())
            {
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "the reader wrote the fourth record into the first" );
            CollectionAssert.AreEqual( new[] { 1, 4 },
                contexts.Select( c => c.PhysicalRecordNumber ).ToArray(),
                "a kept context no longer reports the record it was given for" );
        }

        /// <summary>
        ///     The same, for an ordinary read through a type mapper. That reader is its own assembler, which is
        ///     a different implementation from the one the tests above reach, and it has to answer for its own
        ///     setters. Until it did, a plain mapper read shared nothing.
        /// </summary>
        [TestMethod]
        public void TestATypeMapperRead_SharesOneContext()
        {
            var typed = Mapper().GetReader( new StringReader( TwoRecords ), Options() );
            var inner = (IReaderWithMetadata) typed.Reader;
            var contexts = new List<IRecordContext>();

            while (typed.Read())
            {
                contexts.Add( inner.GetMetadata() );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreSame( contexts[0], contexts[1], "a plain mapper read built a context for each record" );
        }

        /// <summary>A handler that is never called does not stop the context being shared.</summary>
        [TestMethod]
        public void TestAHandlerAndNoErrors_StillSharesOneContext()
        {
            var reader = Assembled( TwoRecords ).Reader;
            reader.RecordError += ( _, e ) => e.IsHandled = true;
            var contexts = new List<IRecordContext>();

            while (reader.Read())
            {
                contexts.Add( ( (IReaderWithMetadata) reader ).GetMetadata() );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreSame( contexts[0], contexts[1], "a handler that saw nothing cost the read its sharing" );
        }

        /// <summary>A handler for a column error reaches the record context the same way.</summary>
        [TestMethod]
        public void TestAColumnErrorHandler_KeepsAContextThatIsNotWrittenToAgain()
        {
            var reader = Assembled( "x,2,3\r\n4,5,6\r\n7,8,9\r\na,11,12\r\n" ).Reader;
            var contexts = new List<IRecordContext>();
            reader.ColumnError += ( _, e ) =>
            {
                contexts.Add( e.ColumnContext!.RecordContext );
                e.IsHandled = true;
                e.Substitution = 0;
            };

            while (reader.Read())
            {
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "the reader wrote the fourth record into the first" );
            CollectionAssert.AreEqual( new[] { 1, 4 },
                contexts.Select( c => c.PhysicalRecordNumber ).ToArray(),
                "a kept context no longer reports the record it was given for" );
        }

        /// <summary>
        ///     A custom mapping that reads a column is given a column context for every record, whatever the
        ///     column is, so the record context behind it must be new for every record. The column here is an
        ///     ordinary one and does not report that it needs a context, so the assembler is what says so.
        /// </summary>
        [TestMethod]
        public void TestACustomMappingOnAnOrdinaryColumn_GetsANewContextForEachRecord()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext?>();
            mapper.CustomMapping( new Int32Column( "First" ) )
                .WithReader( ( IColumnContext? context, Row row, object? value ) =>
                {
                    contexts.Add( context?.RecordContext );
                    row.First = (int) value!;
                } );
            mapper.Property( x => x.Middle );
            mapper.Property( x => x.Last );

            _ = mapper.Read( new StringReader( TwoRecords ), Options() ).ToArray();

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "a custom reader was handed the shared context" );
            CollectionAssert.AreEqual( new[] { 1, 2 },
                contexts.Select( c => c!.PhysicalRecordNumber ).ToArray() );
        }

        /// <summary>A column with a hook is given a column context, which holds the record context.</summary>
        [TestMethod]
        public void TestASpanHook_GetsANewContextForEachRecord()
        {
            var (reader, schema) = Assembled( TwoRecords );
            var contexts = new List<IRecordContext>();
            schema.ColumnDefinitions[1].OnParsingSpan = ( context, _, _ ) =>
            {
                contexts.Add( context!.RecordContext );
                return SpanParsingHooks.Unchanged;
            };

            while (reader.Read())
            {
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
        }

        /// <summary>
        ///     The same, for a hook attached after the first record is read. The reader must decide for each
        ///     record whether the context can be shared, not once for the schema.
        /// </summary>
        [TestMethod]
        public void TestASpanHookAttachedAfterTheFirstRecord_GetsANewContext()
        {
            var (reader, schema) = Assembled( "1,2,3\r\n4,5,6\r\n7,8,9\r\n" );

            Assert.IsTrue( reader.Read() );
            var first = ( (IReaderWithMetadata) reader ).GetMetadata();

            var contexts = new List<IRecordContext>();
            schema.ColumnDefinitions[1].OnParsingSpan = ( context, _, _ ) =>
            {
                contexts.Add( context!.RecordContext );
                return SpanParsingHooks.Unchanged;
            };

            while (reader.Read())
            {
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context after the hook" );
            Assert.AreNotSame( first, contexts[0], "the hook was given the context the shared read used" );
        }

        /// <summary>
        ///     A column fed by the context is on this path since 9.2.2, through a custom mapping. Its reader is
        ///     given a column context, so the record context must be new for each record.
        /// </summary>
        [TestMethod]
        public void TestAMetadataColumn_GetsANewContextForEachRecord()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext>();
            mapper.CustomMapping( new RecordNumberColumn( "rn" ) )
                .WithReader( ( IColumnContext? context, Row row, object? value ) =>
                {
                    contexts.Add( context!.RecordContext );
                    row.First = (int) value!;
                } );
            mapper.Property( x => x.Middle );
            mapper.Property( x => x.Last );

            _ = mapper.Read( new StringReader( "2,3\r\n5,6\r\n" ), Options() ).ToArray();

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
        }

        /// <summary>
        ///     With no handler attached the context is shared, and an error must still name the record it is
        ///     about. The reader refuses to read on after it, so the one instance cannot be overwritten.
        /// </summary>
        [TestMethod]
        public void TestAnErrorWithNoHandler_NamesTheRecordItIsAbout()
        {
            var reader = Assembled( "1,2,3\r\n4,5,6\r\nx,8,9\r\n" ).Reader;

            Assert.IsTrue( reader.Read() );
            Assert.IsTrue( reader.Read() );

            var exception = Assert.ThrowsExactly<RecordProcessingException>( () => reader.Read() );

            Assert.AreEqual( 3, exception.RecordContext.PhysicalRecordNumber );
        }

        public class Row
        {
            public int First { get; set; }

            public int Middle { get; set; }

            public int Last { get; set; }
        }
    }
}
