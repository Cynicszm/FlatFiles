using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatFiles.TypeMapping;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlatFiles.Test
{
    /// <summary>
    ///     A parsing hook that reaches a column after the mapper has built the setter for it still runs.
    /// </summary>
    /// <remarks>
    ///     `Mapper` asks `SupportsTypedParse` once, when it builds the setter. A hook attached after that left a
    ///     typed setter which never looked at it, so the hook did not run and nothing reported an error. Both
    ///     typed setters now ask for each value.
    ///     <para>
    ///         Every test here reads the same records twice: once with the hook attached before the read, and
    ///         once with it attached after the first record. The two runs have to agree on the records that
    ///         follow. That is a stronger statement than "the hook ran", because it also covers what the hook is
    ///         given, what the column does with the answer, and which exception comes out.
    ///     </para>
    ///     <para>
    ///         `OnParsingSpan` is not tested here. The typed parse asks for that one itself, so it already ran.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class LateParsingHookTester
    {
        private const string Input = "1,a,10\n2,b,20\n3,c,30\n";

        private static DelimitedOptions Options()
        {
            return new DelimitedOptions { RecordSeparator = "\n" };
        }

        private static IDelimitedTypeMapper<Row> Mapper()
        {
            var mapper = DelimitedTypeMapper.Define<Row>();
            mapper.Property( x => x.Number );
            mapper.Property( x => x.Text );
            mapper.Property( x => x.Maybe );
            return mapper;
        }

        /// <summary>Reads every record, attaching the hook once the given number of records have been read.</summary>
        private static List<Row> Read( int column, Action<IColumnDefinition> attach, int afterRecords,
            Action<IDelimitedTypeMapper<Row>>? prepare = null )
        {
            var mapper = Mapper();
            prepare?.Invoke( mapper );
            var schema = mapper.GetSchema();
            var reader = mapper.GetReader( new StringReader( Input ), Options() );
            var rows = new List<Row>();
            if (afterRecords == 0)
            {
                attach( schema.ColumnDefinitions[column] );
            }
            while (reader.Read())
            {
                rows.Add( reader.Current );
                if (rows.Count == afterRecords)
                {
                    attach( schema.ColumnDefinitions[column] );
                }
            }
            return rows;
        }

        /// <summary>
        ///     Reads twice, with the hook attached from the start and after the first record, and checks that the
        ///     two runs agree on every record after the first.
        /// </summary>
        private static void AssertLateMatchesEarly( int column, Action<IColumnDefinition> attach )
        {
            var early = Read( column, attach, 0 );
            var late = Read( column, attach, 1 );

            Assert.HasCount( 3, late );
            CollectionAssert.AreEqual(
                early.Skip( 1 ).Select( Describe ).ToArray(),
                late.Skip( 1 ).Select( Describe ).ToArray(),
                "a hook attached after the first record did not do what one attached from the start does" );
            Assert.AreNotEqual( Describe( early[0] ), Describe( late[0] ),
                "the first record is meant to differ; the test proves nothing if it does not" );
        }

        private static string Describe( Row row )
        {
            return $"{row.Number}|{row.Text}|{row.Maybe?.ToString() ?? "null"}";
        }

        /// <summary>Reads with the hook attached at both points and returns the exception each run threw.</summary>
        private static (Type? Early, Type? Late) FailureTypes( int column, Action<IColumnDefinition> attach )
        {
            return (Thrown( () => Read( column, attach, 0 ) ), Thrown( () => Read( column, attach, 1 ) ));
        }

        private static Type? Thrown( Action action )
        {
            try
            {
                action();
                return null;
            }
            catch (Exception exception)
            {
                return exception.GetType();
            }
        }

        /// <summary>A string hook on a column whose member is a string. This is the change.</summary>
        [TestMethod]
        public void TestOnParsing_OnAStringMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 1, column => column.OnParsing = ( _, value ) => value + "!" );
        }

        /// <summary>A string hook on a column whose member is an int.</summary>
        [TestMethod]
        public void TestOnParsing_OnAnIntMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 0, column => column.OnParsing = ( _, value ) => value + "0" );
        }

        /// <summary>A string hook on a column whose member is a nullable int, which uses the other setter.</summary>
        [TestMethod]
        public void TestOnParsing_OnANullableMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 2, column => column.OnParsing = ( _, value ) => value + "0" );
        }

        /// <summary>An object hook on a column whose member is an int.</summary>
        [TestMethod]
        public void TestOnParsed_OnAnIntMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 0, column => column.OnParsed = ( _, value ) => (int) value! * 10 );
        }

        /// <summary>An object hook on a column whose member is a string.</summary>
        [TestMethod]
        public void TestOnParsed_OnAStringMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 1, column => column.OnParsed = ( _, value ) => value + "?" );
        }

        /// <summary>An object hook on a column whose member is a nullable int, which uses the other setter.</summary>
        [TestMethod]
        public void TestOnParsed_OnANullableMember_RunsWhenAttachedLate()
        {
            AssertLateMatchesEarly( 2, column => column.OnParsed = ( _, value ) => (int) value! + 1 );
        }

        /// <summary>
        ///     A hook that answers null for a member that cannot hold one. The member keeps the type's default
        ///     rather than failing, and the late run has to do the same and not leave the parsed value there.
        /// </summary>
        [TestMethod]
        public void TestOnParsed_AnsweringNullForAnIntMember_DoesTheSameLate()
        {
            AssertLateMatchesEarly( 0, column => column.OnParsed = ( _, _ ) => null );

            var late = Read( 0, column => column.OnParsed = ( _, _ ) => null, 1 );
            CollectionAssert.AreEqual( new[] { 1, 0, 0 }, late.Select( r => r.Number ).ToArray(),
                "a null answer did not reach the member" );
        }

        /// <summary>
        ///     A hook that answers a type the member cannot hold. NullableColumnSetter casts where the boxing
        ///     setter assigns, so the two could differ.
        /// </summary>
        [TestMethod]
        public void TestOnParsed_AnsweringTheWrongTypeForANullableMember_FailsTheSameWayLate()
        {
            var (early, late) = FailureTypes( 2, column => column.OnParsed = ( _, _ ) => "not a number" );

            Assert.IsNotNull( early, "the early run was meant to fail" );
            Assert.AreEqual( early, late, "a late hook failed differently from an early one" );
        }

        /// <summary>A hook that fails reaches the column error handler, and a substitution still lands.</summary>
        [TestMethod]
        public void TestALateHookThatFails_ReachesTheColumnErrorHandlerAndTakesTheSubstitution()
        {
            var mapper = Mapper();
            var schema = mapper.GetSchema();
            var reader = mapper.GetReader( new StringReader( Input ), Options() );
            reader.ColumnError += ( _, e ) =>
            {
                e.IsHandled = true;
                e.Substitution = 99;
            };
            var rows = new List<Row>();
            while (reader.Read())
            {
                rows.Add( reader.Current );
                if (rows.Count == 1)
                {
                    schema.ColumnDefinitions[0].OnParsed = ( _, _ ) => throw new InvalidOperationException( "no" );
                }
            }

            Assert.HasCount( 3, rows );
            Assert.AreEqual( 1, rows[0].Number, "the first record ran before the hook was attached" );
            CollectionAssert.AreEqual( new[] { 99, 99 }, rows.Skip( 1 ).Select( r => r.Number ).ToArray(),
                "the handler did not substitute for the records the hook reached" );
        }

        /// <summary>
        ///     The hook is given a column context, and a new one for each record, because the column reports that
        ///     it needs one as soon as the hook is attached.
        /// </summary>
        [TestMethod]
        public void TestALateHook_IsGivenANewContextForEachRecord()
        {
            var contexts = new List<IColumnContext?>();
            Read( 0, column => column.OnParsed = ( context, value ) =>
            {
                contexts.Add( context );
                return value;
            }, 1 );

            Assert.HasCount( 2, contexts );
            Assert.IsNotNull( contexts[0], "the hook was given no column context" );
            Assert.IsNotNull( contexts[1] );
            Assert.AreNotSame( contexts[0], contexts[1], "two records shared one column context" );
            Assert.AreNotSame( contexts[0]!.RecordContext, contexts[1]!.RecordContext,
                "two records shared one record context" );
        }

        public class Row
        {
            public int Number { get; set; }

            public string Text { get; set; } = string.Empty;

            public int? Maybe { get; set; }
        }
    }
}
