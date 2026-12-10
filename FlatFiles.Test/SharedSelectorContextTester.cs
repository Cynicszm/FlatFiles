using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatFiles.TypeMapping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlatFiles.Test
{
    /// <summary>
    ///     A read through a selector shares one record context, where every mapping behind the selector allows
    ///     it. Which mapping takes a record is not known until the record is read, so the answer covers all of
    ///     them at once.
    ///     <para>
    ///         The matchers here read the record's text. A matcher that reads the values takes the reader off
    ///         the path that reads straight onto an entity, so it never shared a context and still does not.
    ///     </para>
    /// </summary>
    [TestClass]
    public class SharedSelectorContextTester
    {
        private static DelimitedOptions Options()
        {
            return new DelimitedOptions { RecordSeparator = "\r\n" };
        }

        private static IDelimitedTypeMapper<Row> Plain()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            mapper.Property( x => x.Tag );
            mapper.Property( x => x.Value );
            return mapper;
        }

        /// <summary>Two plain mappings behind a selector: one context serves the whole read.</summary>
        [TestMethod]
        public void TestTwoPlainMappings_ShareOneContext()
        {
            var selector = new DelimitedTypeMapperSelector();
            selector.WhenText( record => record[0] == 'a' ).Use( Plain() );
            selector.WithDefault( Plain() );

            var reader = selector.GetReader( new StringReader( "a,1\r\nb,2\r\n" ), Options() );
            var inner = (IReaderWithMetadata) reader.Reader;
            var contexts = new List<IRecordContext>();

            while (reader.Read())
            {
                contexts.Add( inner.GetMetadata() );
            }

            Assert.HasCount( 2, contexts );
            Assert.AreSame( contexts[0], contexts[1], "a selector read built a context for each record" );
        }

        /// <summary>
        ///     One mapping with a custom reader stops the whole selector sharing, because the record it takes is
        ///     not known in advance. The records are custom, plain, custom, so the two contexts the custom reader
        ///     keeps are one and three.
        /// </summary>
        [TestMethod]
        public void TestOneCustomReaderBehindASelector_StopsTheSharing()
        {
            var custom = DelimitedTypeMapper.Define<Row>();
            var contexts = new List<IRecordContext?>();
            custom.Property( x => x.Tag );
            custom.CustomMapping( new Int32Column( "Value" ) )
                .WithReader( ( IColumnContext? context, Row row, object? value ) =>
                {
                    contexts.Add( context?.RecordContext );
                    row.Value = (int) value!;
                } );

            var selector = new DelimitedTypeMapperSelector();
            selector.WhenText( record => record[0] == 'a' ).Use( custom );
            selector.WithDefault( Plain() );

            var reader = selector.GetReader( new StringReader( "a,1\r\nb,2\r\na,3\r\n" ), Options() );
            while (reader.Read())
            {
            }

            Assert.HasCount( 2, contexts );
            Assert.AreNotSame( contexts[0], contexts[1], "a custom reader was handed the shared context" );
            CollectionAssert.AreEqual( new[] { 1, 3 },
                contexts.Select( c => c!.PhysicalRecordNumber ).ToArray(),
                "a kept context no longer reports the record it was given for" );
        }

        public class Row
        {
            public string Tag { get; set; } = string.Empty;

            public int Value { get; set; }
        }
    }
}
