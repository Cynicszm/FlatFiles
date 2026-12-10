using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatFiles.TypeMapping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlatFiles.Test
{
    /// <summary>
    ///     The same as <see cref="SharedRecordContextTester" />, for the fixed-length reader. A record that goes
    ///     straight onto an entity does not get a record context of its own, if nothing sees that context.
    /// </summary>
    /// <remarks>
    ///     Measured by slope, thirteen columns twenty characters wide: 1,168.0 bytes a record became 1,096.0.
    ///     That is the same 72 bytes the delimited reader saves. What is left is the text of the record, which
    ///     this reader copies once for each record, and that is a different thing.
    /// </remarks>
    [TestClass]
    public class SharedFixedLengthContextTester
    {
        private const int Width = 5;

        private const string TwoRecords = "1    2    3    \r\n4    5    6    \r\n";

        private const string BadGoodGoodBad =
            "x    2    3    \r\n4    5    6    \r\n7    8    9    \r\na    1    2    \r\n";

        private static FixedLengthOptions Options()
        {
            return new FixedLengthOptions { RecordSeparator = "\r\n" };
        }

        private static IFixedLengthTypeMapper<Row> Mapper()
        {
            var mapper = FixedLengthTypeMapper.Define<Row>();
            mapper.Property( x => x.First, Width );
            mapper.Property( x => x.Middle, Width );
            mapper.Property( x => x.Last, Width );
            return mapper;
        }

        /// <summary>A reader that reads onto an entity, built so the test can reach the record context.</summary>
        private static (FixedLengthReader Reader, FixedLengthSchema Schema) Assembled( string text )
        {
            var mapper = Mapper();
            var schema = mapper.GetSchema();
            var reader = new FixedLengthReader( new StringReader( text ), schema, Options() );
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
            var reader = Assembled( BadGoodGoodBad ).Reader;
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

        /// <summary>A handler for a column error reaches the record context the same way.</summary>
        [TestMethod]
        public void TestAColumnErrorHandler_KeepsAContextThatIsNotWrittenToAgain()
        {
            var reader = Assembled( BadGoodGoodBad ).Reader;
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
        ///     A handler for a read record is given a context before the shared one exists, so it keeps a
        ///     context of its own for every record. This reader has that hand-out point and the delimited one
        ///     does not.
        /// </summary>
        [TestMethod]
        public void TestARecordReadHandler_GetsAContextOfItsOwnForEachRecord()
        {
            var reader = Assembled( "1    2    3    \r\n4    5    6    \r\n7    8    9    \r\n" ).Reader;
            var contexts = new List<IRecordContext>();
            reader.RecordRead += ( _, e ) => contexts.Add( e.RecordContext );

            while (reader.Read())
            {
            }

            Assert.HasCount( 3, contexts );
            CollectionAssert.AreEqual( new[] { 1, 2, 3 },
                contexts.Select( c => c.PhysicalRecordNumber ).ToArray(),
                "a kept context no longer reports the record it was given for" );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one context" );
            Assert.AreNotSame( contexts[1], contexts[2], "two records shared one context" );
        }

        /// <summary>
        ///     A hook attached after the first record is read. The reader must decide for each record whether
        ///     the context can be shared, not once for the schema.
        /// </summary>
        [TestMethod]
        public void TestASpanHookAttachedAfterTheFirstRecord_GetsANewContext()
        {
            var (reader, schema) = Assembled( "1    2    3    \r\n4    5    6    \r\n7    8    9    \r\n" );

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
        ///     A custom mapping that reads a column takes a column context whatever the column is, so the record
        ///     context behind it must be new for every record.
        /// </summary>
        [TestMethod]
        public void TestACustomMappingOnAnOrdinaryColumn_GetsANewContextForEachRecord()
        {
            var mapper = FixedLengthTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext?>();
            mapper.CustomMapping( new Int32Column( "First" ), Width )
                .WithReader( ( IColumnContext? context, Row row, object? value ) =>
                {
                    contexts.Add( context?.RecordContext );
                    row.First = (int) value!;
                } );
            mapper.Property( x => x.Middle, Width );
            mapper.Property( x => x.Last, Width );

            _ = mapper.Read( new StringReader( TwoRecords ), Options() ).ToArray();

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "a custom reader was handed the shared context" );
            CollectionAssert.AreEqual( new[] { 1, 2 },
                contexts.Select( c => c!.PhysicalRecordNumber ).ToArray() );
        }

        public class Row
        {
            public int First { get; set; }

            public int Middle { get; set; }

            public int Last { get; set; }
        }
    }
}
