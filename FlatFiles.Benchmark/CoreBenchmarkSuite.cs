using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using FlatFiles.TypeMapping;

namespace FlatFiles.Benchmark
{
    // Partial because CsvHelper 34 generates the mapping for the nested Person type, and the generator
    // requires every containing type to be partial.
    public partial class CoreBenchmarkSuite
    {
        private readonly string data;
        private readonly string quotedData;

        public CoreBenchmarkSuite()
        {
            string[] headers =
            [
                "FirstName", "LastName", "Age", "Street1", "Street2", "City", "State", "Zip", "FavouriteColour", "FavouriteFood", "FavouriteSport", "CreatedOn", "IsActive"
            ];
            string[] values =
            [
                "John", "Smith", "29", "West Street Rd", "Apt 23", "Lexington", "DE", "001569", "Blue", "Cheese and Crackers", "Soccer", "2017-01-01", "true"
            ];
            var header = string.Join( ",", headers );
            var record = string.Join( ",", values );
            data = string.Join( Environment.NewLine, new[] { header }.Concat( Enumerable.Repeat( 0, 10000 ).Select( _ => record ) ) );

            string[] quotedValues =
            [
                "Joe", "Smith", "29", "\"West Street Rd, Apt. 23\"", "ATTN: Will Smith", "Lexington", "DE", "001569", "Blue", "\"Cheese, and Crackers\"", "Soccer", "2017-01-01", "true"
            ];
            var quotedRecord = string.Join( ",", quotedValues );
            quotedData = string.Join( Environment.NewLine, new[] { header }.Concat( Enumerable.Repeat( 0, 10000 ).Select( _ => quotedRecord ) ) );

            sample = [.. GetMapper().Read( new StringReader( data ), new DelimitedOptions { IsFirstRecordSchema = true } )];
            var fixedLengthWriter = new StringWriter();
            GetFixedLengthMapper().Write( fixedLengthWriter, sample, FixedLengthOptions );
            fixedLengthData = fixedLengthWriter.ToString();

            quotedSample = [.. GetMapper().Read( new StringReader( quotedData ), new DelimitedOptions { IsFirstRecordSchema = true } )];
            fieldSample = [.. sample.Select( ToFieldPerson )];
            valueSample = [.. sample.Select( ToValues )];
            textSample = [.. sample.Select( ToText )];
        }

        private static readonly FixedLengthOptions FixedLengthOptions = new() { RecordSeparator = Environment.NewLine };

        // CsvHelper 34 takes the culture as an option instead of a constructor argument. These are built once:
        // building them for each record would measure the option objects rather than the library.
        private static readonly CsvHelper.CsvReaderOptions CsvHelperReaderOptions =
            new() { FormatProvider = CultureInfo.InvariantCulture };

        private static readonly CsvHelper.CsvWriterOptions CsvHelperWriterOptions =
            new() { FormatProvider = CultureInfo.InvariantCulture };

        private readonly List<Person> sample;
        private readonly string fixedLengthData;

        // The writing benchmarks are given their entities and their value arrays already built, so that what they
        // measure is the cost of writing rather than the cost of preparing something to write.
        private readonly List<Person> quotedSample;
        private readonly List<FieldPerson> fieldSample;
        private readonly List<object?[]> valueSample;
        private readonly List<object?[]> textSample;

        private static IDelimitedTypeMapper<Person> GetMapper()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );
            return mapper;
        }

        private static IFixedLengthTypeMapper<Person> GetFixedLengthMapper()
        {
            var mapper = FixedLengthTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName, 10 );
            mapper.Property( x => x.LastName, 10 );
            mapper.Property( x => x.Age, 3 );
            mapper.Property( x => x.Street1, 20 );
            mapper.Property( x => x.Street2, 10 );
            mapper.Property( x => x.City, 12 );
            mapper.Property( x => x.State, 2 );
            mapper.Property( x => x.Zip, 6 );
            mapper.Property( x => x.FavouriteColour, 8 );
            mapper.Property( x => x.FavouriteFood, 20 );
            mapper.Property( x => x.FavouriteSport, 8 );
            mapper.Property( x => x.CreatedOn, 10 ).OutputFormat( "yyyy-MM-dd" );
            mapper.Property( x => x.IsActive, 5 );
            return mapper;
        }

        private static IDelimitedTypeMapper<FieldPerson> GetFieldMapper()
        {
            var mapper = DelimitedTypeMapper.Define( () => new FieldPerson() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );
            return mapper;
        }

        private static IDelimitedTypeMapper<Person> GetUnoptimisedMapper()
        {
            var mapper = GetMapper();
            mapper.OptimiseMapping( false );
            return mapper;
        }

        private static IDelimitedTypeMapper<Person> GetCustomMappingMapper( bool optimise )
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.OptimiseMapping( optimise );
            mapper.CustomMapping( new StringColumn( "FirstName" ) ).WithWriter( p => p.FirstName );
            mapper.CustomMapping( new StringColumn( "LastName" ) ).WithWriter( p => p.LastName );
            mapper.CustomMapping( new Int32Column( "Age" ) ).WithWriter( p => p.Age );
            mapper.CustomMapping( new StringColumn( "Street1" ) ).WithWriter( p => p.Street1 );
            mapper.CustomMapping( new StringColumn( "Street2" ) ).WithWriter( p => p.Street2 );
            mapper.CustomMapping( new StringColumn( "City" ) ).WithWriter( p => p.City );
            mapper.CustomMapping( new StringColumn( "State" ) ).WithWriter( p => p.State );
            mapper.CustomMapping( new StringColumn( "Zip" ) ).WithWriter( p => p.Zip );
            mapper.CustomMapping( new StringColumn( "FavouriteColour" ) ).WithWriter( p => p.FavouriteColour );
            mapper.CustomMapping( new StringColumn( "FavouriteFood" ) ).WithWriter( p => p.FavouriteFood );
            mapper.CustomMapping( new StringColumn( "FavouriteSport" ) ).WithWriter( p => p.FavouriteSport );
            mapper.CustomMapping( new DateTimeColumn( "CreatedOn" ) ).WithWriter( p => p.CreatedOn );
            mapper.CustomMapping( new BooleanColumn( "IsActive" ) ).WithWriter( p => p.IsActive );
            return mapper;
        }

        private static FixedLengthSchema GetFixedLengthSchema()
        {
            var schema = new FixedLengthSchema();
            schema.AddColumn( new StringColumn( "FirstName" ), new Window( 10 ) );
            schema.AddColumn( new StringColumn( "LastName" ), new Window( 10 ) );
            schema.AddColumn( new Int32Column( "Age" ), new Window( 3 ) );
            schema.AddColumn( new StringColumn( "Street1" ), new Window( 20 ) );
            schema.AddColumn( new StringColumn( "Street2" ), new Window( 10 ) );
            schema.AddColumn( new StringColumn( "City" ), new Window( 12 ) );
            schema.AddColumn( new StringColumn( "State" ), new Window( 2 ) );
            schema.AddColumn( new StringColumn( "Zip" ), new Window( 6 ) );
            schema.AddColumn( new StringColumn( "FavouriteColour" ), new Window( 8 ) );
            schema.AddColumn( new StringColumn( "FavouriteFood" ), new Window( 20 ) );
            schema.AddColumn( new StringColumn( "FavouriteSport" ), new Window( 8 ) );
            schema.AddColumn( new DateTimeColumn( "CreatedOn" ) { OutputFormat = "yyyy-MM-dd" }, new Window( 10 ) );
            schema.AddColumn( new BooleanColumn( "IsActive" ), new Window( 5 ) );
            return schema;
        }

        private static FieldPerson ToFieldPerson( Person person )
        {
            return new FieldPerson
            {
                FirstName = person.FirstName,
                LastName = person.LastName,
                Age = person.Age,
                Street1 = person.Street1,
                Street2 = person.Street2,
                City = person.City,
                State = person.State,
                Zip = person.Zip,
                FavouriteColour = person.FavouriteColour,
                FavouriteFood = person.FavouriteFood,
                FavouriteSport = person.FavouriteSport,
                CreatedOn = person.CreatedOn,
                IsActive = person.IsActive
            };
        }

        // A writer with no schema treats every column as a string column, so the schemaless benchmark is given its
        // values already turned into text rather than being asked to convert them.
        private static object?[] ToText( Person person )
        {
            return
            [
                person.FirstName, person.LastName, person.Age.ToString(), person.Street1, person.Street2, person.City,
                person.State, person.Zip, person.FavouriteColour, person.FavouriteFood, person.FavouriteSport,
                person.CreatedOn?.ToString(), person.IsActive.ToString()
            ];
        }

        private static object?[] ToValues( Person person )
        {
            return
            [
                person.FirstName, person.LastName, person.Age, person.Street1, person.Street2, person.City, person.State,
                person.Zip, person.FavouriteColour, person.FavouriteFood, person.FavouriteSport, person.CreatedOn, person.IsActive
            ];
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_Write()
        {
            var writer = new StringWriter();
            GetMapper().Write( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public int RunFlatFiles_FixedLength_TypeMapper_Read()
        {
            return GetFixedLengthMapper().Read( new StringReader( fixedLengthData ), FixedLengthOptions ).Count();
        }

        [Benchmark]
        public string RunFlatFiles_FixedLength_TypeMapper_Write()
        {
            var writer = new StringWriter();
            GetFixedLengthMapper().Write( writer, sample, FixedLengthOptions );
            return writer.ToString();
        }

        // CsvHelper 34 has no synchronous WriteRecords. A record is written with CsvRecordWriter<T> and
        // the record is ended by the writer. CsvWriter.Create replaces the constructor, and the culture is
        // an option rather than an argument.
        [Benchmark]
        public string RunCsvHelper_Write()
        {
            var writer = new StringWriter();
            using (var csvWriter = CsvHelper.CsvWriter.Create( writer, CsvHelperWriterOptions, true ))
            {
                var records = CsvHelper.CsvRecordWriter.Create<Person>();
                records.WriteHeader( csvWriter );
                csvWriter.EndRecord();
                foreach (var person in sample)
                {
                    records.Write( csvWriter, person );
                    csvWriter.EndRecord();
                }
            }
            return writer.ToString();
        }

        [Benchmark]
        public async Task<string> RunFlatFiles_TypeMapper_Async_Write()
        {
            var writer = new StringWriter();
            await GetMapper().WriteAsync( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } ).ConfigureAwait( false );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_Quoted_Write()
        {
            var writer = new StringWriter();
            GetMapper().Write( writer, quotedSample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_Fields_Write()
        {
            var writer = new StringWriter();
            GetFieldMapper().Write( writer, fieldSample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_Unoptimised_Write()
        {
            var writer = new StringWriter();
            GetUnoptimisedMapper().Write( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_CustomMapping_Write()
        {
            var writer = new StringWriter();
            GetCustomMappingMapper( true ).Write( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_TypeMapper_CustomMapping_Unoptimised_Write()
        {
            var writer = new StringWriter();
            GetCustomMappingMapper( false ).Write( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_AutoMapped_Write()
        {
            var writer = new StringWriter();
            var typedWriter = DelimitedTypeMapper.GetAutoMappedWriter<Person>( writer );
            foreach (var person in sample)
            {
                typedWriter.Write( person );
            }
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_NoSchema_Write()
        {
            var writer = new StringWriter();
            var csvWriter = new DelimitedWriter( writer );
            foreach (var values in textSample)
            {
                csvWriter.Write( values );
            }
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_Schema_Write()
        {
            var writer = new StringWriter();
            var csvWriter = new DelimitedWriter( writer, GetSchema(), new DelimitedOptions { IsFirstRecordSchema = true } );
            foreach (var values in valueSample)
            {
                csvWriter.Write( values );
            }
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_Schema_FormatProvider_Write()
        {
            var writer = new StringWriter();
            var options = new DelimitedOptions { IsFirstRecordSchema = true, FormatProvider = CultureInfo.InvariantCulture };
            var csvWriter = new DelimitedWriter( writer, GetSchema(), options );
            foreach (var values in valueSample)
            {
                csvWriter.Write( values );
            }
            return writer.ToString();
        }

        [Benchmark]
        public string RunFlatFiles_FixedLength_Schema_Write()
        {
            var writer = new StringWriter();
            var fixedLengthWriter = new FixedLengthWriter( writer, GetFixedLengthSchema(), FixedLengthOptions );
            foreach (var values in valueSample)
            {
                fixedLengthWriter.Write( values );
            }
            return writer.ToString();
        }

        // CsvHelper 34 has no sequential asynchronous record write either. Its only asynchronous record
        // method is ParallelWriteRecordsAsync, which uses more than one thread and does not measure the same
        // thing as the row above. This writes each record synchronously and ends it asynchronously, which is
        // the nearest sequential equivalent.
        [Benchmark]
        public async Task<string> RunCsvHelper_Async_Write()
        {
            var writer = new StringWriter();
            var csvWriter = CsvHelper.CsvWriter.Create( writer, CsvHelperWriterOptions, true );
            await using (csvWriter.ConfigureAwait( false ))
            {
                var records = CsvHelper.CsvRecordWriter.Create<Person>();
                records.WriteHeader( csvWriter );
                await csvWriter.EndRecordAsync().ConfigureAwait( false );
                foreach (var person in sample)
                {
                    records.Write( csvWriter, person );
                    await csvWriter.EndRecordAsync().ConfigureAwait( false );
                }
            }
            return writer.ToString();
        }

        // The floor: the same records turned into the same text with nothing in the way. Everything above is paying
        // for a schema, quoting and error handling that this does not do.
        [Benchmark]
        public string RunStringJoin_Write()
        {
            var builder = new StringBuilder();
            builder.Append( "FirstName,LastName,Age,Street1,Street2,City,State,Zip,FavouriteColour,FavouriteFood,FavouriteSport,CreatedOn,IsActive" );
            builder.Append( Environment.NewLine );
            foreach (var person in sample)
            {
                builder.Append( person.FirstName ).Append( ',' )
                    .Append( person.LastName ).Append( ',' )
                    .Append( person.Age ).Append( ',' )
                    .Append( person.Street1 ).Append( ',' )
                    .Append( person.Street2 ).Append( ',' )
                    .Append( person.City ).Append( ',' )
                    .Append( person.State ).Append( ',' )
                    .Append( person.Zip ).Append( ',' )
                    .Append( person.FavouriteColour ).Append( ',' )
                    .Append( person.FavouriteFood ).Append( ',' )
                    .Append( person.FavouriteSport ).Append( ',' )
                    .Append( person.CreatedOn?.ToString() ).Append( ',' )
                    .Append( person.IsActive ).Append( Environment.NewLine );
            }
            return builder.ToString();
        }

        [Benchmark]
        public void RunFlatFiles_NoSchema_Read()
        {
            var reader = new StringReader( data );
            var csvReader = new DelimitedReader( reader );
            var people = new List<object?[]>();
            while (csvReader.Read())
            {
                people.Add( csvReader.GetValues() );
            }
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        [Benchmark]
        public void RunFlatFiles_Schema_FormatProvider_Read()
        {
            var reader = new StringReader( data );
            var options = new DelimitedOptions { IsFirstRecordSchema = true, FormatProvider = CultureInfo.InvariantCulture };
            var csvReader = new DelimitedReader( reader, GetSchema(), options );
            while (csvReader.Read())
            {
                GC.KeepAlive( csvReader.GetValues() );
            }
        }

        [Benchmark]
        public async Task RunFlatFiles_TypeMapper_Async_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var textReader = new StringReader( data );
            var reader = mapper.GetReader( textReader, new DelimitedOptions { IsFirstRecordSchema = true } );
            var people = new List<Person>();
            await foreach (var person in reader.ReadAllAsync().ConfigureAwait( false ))
            {
                people.Add( person );
            }
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_Quoted_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var reader = new StringReader( quotedData );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_Fields_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new FieldPerson() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_Unoptimised_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.OptimiseMapping( false );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        /// <summary>
        ///     The same mapping as <see cref="RunFlatFiles_TypeMapper_Read" /> with one member declared as a custom
        ///     mapping rather than a property, which is what a mapping looks like when a member needs something the
        ///     fluent API does not offer.
        /// </summary>
        /// <remarks>
        ///     A mapping needs a setter for every column or it uses none of them, and no setter is built for a
        ///     custom mapping, so one of these takes the other twelve columns off the assembled path with it. The
        ///     difference against the benchmark above is what that costs; the twelve are doing exactly the same
        ///     work either way.
        /// </remarks>
        [Benchmark]
        public void RunFlatFiles_TypeMapper_OneCustomMapping_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.CustomMapping( new Int32Column( "Age" ) ).WithReader( ( Person p, object? v ) => p.Age = (int) v! );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        /// <summary>
        ///     Thirteen ordinary properties on the entity the record number benchmark below uses, so that the two
        ///     differ only by the record number column.
        /// </summary>
        [Benchmark]
        public void RunFlatFiles_TypeMapper_Numbered_Read()
        {
            var reader = new StringReader( data );
            _ = NumberedMapper().Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        /// <summary>
        ///     The same, with a column whose value comes from the context rather than the record.
        /// </summary>
        /// <remarks>
        ///     A custom mapping is the only way to put such a column on a member, so this is what asking for the
        ///     record number costs: one more column to walk, and every value in the record parsed as an object
        ///     because the mapping no longer has setters.
        /// </remarks>
        [Benchmark]
        public void RunFlatFiles_TypeMapper_RecordNumber_Read()
        {
            var mapper = NumberedMapper();
            mapper.CustomMapping( new RecordNumberColumn( "RecordNumber" ) )
                .WithReader( ( NumberedPerson p, object? v ) => p.RecordNumber = (int) v! )
                .WithWriter( ( NumberedPerson p ) => p.RecordNumber );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        /// <summary>
        ///     The writing side of <see cref="RunFlatFiles_TypeMapper_OneCustomMapping_Read" />, against
        ///     <see cref="RunFlatFiles_TypeMapper_Write" />.
        /// </summary>
        [Benchmark]
        public string RunFlatFiles_TypeMapper_OneCustomMapping_Write()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.CustomMapping( new Int32Column( "Age" ) ).WithWriter( ( Person p ) => p.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );

            var writer = new StringWriter();
            mapper.Write( writer, sample, new DelimitedOptions { IsFirstRecordSchema = true } );
            return writer.ToString();
        }

        private static IDelimitedTypeMapper<NumberedPerson> NumberedMapper()
        {
            var mapper = DelimitedTypeMapper.Define( () => new NumberedPerson() );
            mapper.Property( x => x.FirstName );
            mapper.Property( x => x.LastName );
            mapper.Property( x => x.Age );
            mapper.Property( x => x.Street1 );
            mapper.Property( x => x.Street2 );
            mapper.Property( x => x.City );
            mapper.Property( x => x.State );
            mapper.Property( x => x.Zip );
            mapper.Property( x => x.FavouriteColour );
            mapper.Property( x => x.FavouriteFood );
            mapper.Property( x => x.FavouriteSport );
            mapper.Property( x => x.CreatedOn );
            mapper.Property( x => x.IsActive );
            return mapper;
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_CustomMapping_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.CustomMapping( new StringColumn( "FirstName" ) ).WithReader( p => p.FirstName );
            mapper.CustomMapping( new StringColumn( "LastName" ) ).WithReader( p => p.LastName );
            mapper.CustomMapping( new Int32Column( "Age" ) ).WithReader( p => p.Age );
            mapper.CustomMapping( new StringColumn( "Street1" ) ).WithReader( p => p.Street1 );
            mapper.CustomMapping( new StringColumn( "Street2" ) ).WithReader( p => p.Street2 );
            mapper.CustomMapping( new StringColumn( "City" ) ).WithReader( p => p.City );
            mapper.CustomMapping( new StringColumn( "State" ) ).WithReader( p => p.State );
            mapper.CustomMapping( new StringColumn( "Zip" ) ).WithReader( p => p.Zip );
            mapper.CustomMapping( new StringColumn( "FavouriteColour" ) ).WithReader( p => p.FavouriteColour );
            mapper.CustomMapping( new StringColumn( "FavouriteFood)" ) ).WithReader( p => p.FavouriteFood );
            mapper.CustomMapping( new StringColumn( "FavouriteSport" ) ).WithReader( p => p.FavouriteSport );
            mapper.CustomMapping( new DateTimeColumn( "CreatedOn" ) ).WithReader( p => p.CreatedOn );
            mapper.CustomMapping( new BooleanColumn( "IsActive" ) ).WithReader( p => p.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        [Benchmark]
        public void RunFlatFiles_TypeMapper_CustomMapping_Unoptimised_Read()
        {
            var mapper = DelimitedTypeMapper.Define( () => new Person() );
            mapper.OptimiseMapping( false );
            mapper.CustomMapping( new StringColumn( "FirstName" ) ).WithReader( p => p.FirstName );
            mapper.CustomMapping( new StringColumn( "LastName" ) ).WithReader( p => p.LastName );
            mapper.CustomMapping( new Int32Column( "Age" ) ).WithReader( p => p.Age );
            mapper.CustomMapping( new StringColumn( "Street1" ) ).WithReader( p => p.Street1 );
            mapper.CustomMapping( new StringColumn( "Street2" ) ).WithReader( p => p.Street2 );
            mapper.CustomMapping( new StringColumn( "City" ) ).WithReader( p => p.City );
            mapper.CustomMapping( new StringColumn( "State" ) ).WithReader( p => p.State );
            mapper.CustomMapping( new StringColumn( "Zip" ) ).WithReader( p => p.Zip );
            mapper.CustomMapping( new StringColumn( "FavouriteColour" ) ).WithReader( p => p.FavouriteColour );
            mapper.CustomMapping( new StringColumn( "FavouriteFood)" ) ).WithReader( p => p.FavouriteFood );
            mapper.CustomMapping( new StringColumn( "FavouriteSport" ) ).WithReader( p => p.FavouriteSport );
            mapper.CustomMapping( new DateTimeColumn( "CreatedOn" ) ).WithReader( p => p.CreatedOn );
            mapper.CustomMapping( new BooleanColumn( "IsActive" ) ).WithReader( p => p.IsActive );

            var reader = new StringReader( data );
            _ = mapper.Read( reader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        [Benchmark]
        public void RunFlatFiles_AutoMapped_Read()
        {
            var reader = new StringReader( data );
            var csvReader = DelimitedTypeMapper.GetAutoMappedReader<Person>( reader );
            var people = new List<Person>();
            foreach (var person in csvReader.ReadAll())
            {
                people.Add( person );
            }
        }

        [Benchmark]
        public async Task RunFlatFiles_AutoMapped_Async_Read()
        {
            var reader = new StringReader( data );
            var csvReader = await DelimitedTypeMapper.GetAutoMappedReaderAsync<Person>( reader );
            var people = new List<Person>();
            while (await csvReader.ReadAsync().ConfigureAwait( false ))
            {
                people.Add( csvReader.Current );
            }
        }

        [Benchmark]
        public void RunFlatFiles_FlatFileDataReader_ByPosition_Read()
        {
            var reader = new StringReader( data );
            var schema = GetSchema();
            var csvReader = new DelimitedReader( reader, schema, new DelimitedOptions { IsFirstRecordSchema = true } );
            var dataReader = new FlatFileDataReader( csvReader );
            var people = new List<Person>();
            while (dataReader.Read())
            {
                var person = new Person
                {
                    FirstName = dataReader.GetString( 0 )!,
                    LastName = dataReader.GetString( 1 )!,
                    Age = dataReader.GetInt32( 2 ),
                    Street1 = dataReader.GetString( 3 )!,
                    Street2 = dataReader.GetString( 4 )!,
                    City = dataReader.GetString( 5 )!,
                    State = dataReader.GetString( 6 )!,
                    Zip = dataReader.GetString( 7 )!,
                    FavouriteColour = dataReader.GetString( 8 )!,
                    FavouriteFood = dataReader.GetString( 9 )!,
                    FavouriteSport = dataReader.GetString( 10 )!,
                    CreatedOn = dataReader.GetDateTime( 11 ),
                    IsActive = dataReader.GetBoolean( 12 )
                };
                people.Add( person );
            }
        }

        [Benchmark]
        public void RunFlatFiles_FlatFileDataReader_ByName_Read()
        {
            var reader = new StringReader( data );
            var schema = GetSchema();
            var csvReader = new DelimitedReader( reader, schema, new DelimitedOptions { IsFirstRecordSchema = true } );
            var dataReader = new FlatFileDataReader( csvReader );
            var people = new List<Person>();
            while (dataReader.Read())
            {
                var person = new Person
                {
                    FirstName = dataReader.GetString( "FirstName" ),
                    LastName = dataReader.GetString( "LastName" ),
                    Age = dataReader.GetInt32( "Age" ),
                    Street1 = dataReader.GetString( "Street1" ),
                    Street2 = dataReader.GetString( "Street2" ),
                    City = dataReader.GetString( "City" ),
                    State = dataReader.GetString( "State" ),
                    Zip = dataReader.GetString( "Zip" ),
                    FavouriteColour = dataReader.GetString( "FavouriteColour" ),
                    FavouriteFood = dataReader.GetString( "FavouriteFood" ),
                    FavouriteSport = dataReader.GetString( "FavouriteSport" ),
                    CreatedOn = dataReader.GetDateTime( "CreatedOn" ),
                    IsActive = dataReader.GetBoolean( "IsActive" )
                };
                people.Add( person );
            }
        }

        [Benchmark]
        public void RunFlatFiles_FlatFileDataReader_GetValue_Read()
        {
            var reader = new StringReader( data );
            var schema = GetSchema();
            var csvReader = new DelimitedReader( reader, schema, new DelimitedOptions { IsFirstRecordSchema = true } );
            var dataReader = new FlatFileDataReader( csvReader );
            var people = new List<Person>();
            while (dataReader.Read())
            {
                var person = new Person
                {
                    FirstName = dataReader.GetValue<string>( 0 )!,
                    LastName = dataReader.GetValue<string>( 1 )!,
                    Age = dataReader.GetValue<int>( 2 ),
                    Street1 = dataReader.GetValue<string>( 3 )!,
                    Street2 = dataReader.GetValue<string>( 4 )!,
                    City = dataReader.GetValue<string>( 5 )!,
                    State = dataReader.GetValue<string>( 6 )!,
                    Zip = dataReader.GetValue<string>( 7 )!,
                    FavouriteColour = dataReader.GetValue<string>( 8 )!,
                    FavouriteFood = dataReader.GetValue<string>( 9 )!,
                    FavouriteSport = dataReader.GetValue<string>( 10 )!,
                    CreatedOn = dataReader.GetValue<DateTime?>( 11 ),
                    IsActive = dataReader.GetValue<bool>( 12 )
                };
                people.Add( person );
            }
        }

        [Benchmark]
        public void RunFlatFiles_DataTable_Read()
        {
            var reader = new StringReader( data );
            var schema = GetSchema();
            var csvReader = new DelimitedReader( reader, schema, new DelimitedOptions { IsFirstRecordSchema = true } );
            var dataTable = new DataTable();
            dataTable.ReadFlatFile( csvReader );
        }

        private static DelimitedSchema GetSchema()
        {
            var schema = new DelimitedSchema();
            schema.AddColumn( new StringColumn( "FirstName" ) );
            schema.AddColumn( new StringColumn( "LastName" ) );
            schema.AddColumn( new Int32Column( "Age" ) );
            schema.AddColumn( new StringColumn( "Street1" ) );
            schema.AddColumn( new StringColumn( "Street2" ) );
            schema.AddColumn( new StringColumn( "City" ) );
            schema.AddColumn( new StringColumn( "State" ) );
            schema.AddColumn( new StringColumn( "Zip" ) );
            schema.AddColumn( new StringColumn( "FavouriteColour" ) );
            schema.AddColumn( new StringColumn( "FavouriteFood" ) );
            schema.AddColumn( new StringColumn( "FavouriteSport" ) );
            schema.AddColumn( new DateTimeColumn( "CreatedOn" ) );
            schema.AddColumn( new BooleanColumn( "IsActive" ) );
            return schema;
        }

        [Benchmark]
        public void RunCsvHelper_Read()
        {
            var reader = new StringReader( data );
            using var csvReader = CsvHelper.CsvReader.Create( reader, CsvHelperReaderOptions, true );
            var people = new List<Person>();
            foreach (var person in csvReader.GetRecords<Person>())
            {
                people.Add( person );
            }
        }

        [Benchmark]
        public async Task RunCsvHelper_Async_Read()
        {
            var reader = new StringReader( data );
            var csvReader = CsvHelper.CsvReader.Create( reader, CsvHelperReaderOptions, true );
            var people = new List<Person>();
            await using (csvReader.ConfigureAwait( false ))
            {
                await foreach (var person in csvReader.GetRecordsAsync<Person>().ConfigureAwait( false ))
                {
                    people.Add( person );
                }
            }
        }

        [Benchmark]
        public void RunCsvHelper_Quoted_Read()
        {
            var reader = new StringReader( quotedData );
            using var csvReader = CsvHelper.CsvReader.Create( reader, CsvHelperReaderOptions, true );
            var people = new List<Person>();
            foreach (var person in csvReader.GetRecords<Person>())
            {
                people.Add( person );
            }
        }

        [Benchmark]
        public void RunStringSplit_Read()
        {
            var lines = data.Split( Environment.NewLine );
            var records = lines.Skip( 1 ).Select( l => l.Split( "," ) );
            var people = new List<Person>();
            foreach (var record in records)
            {
                var person = new Person
                {
                    FirstName = record[0],
                    LastName = record[1],
                    Age = int.Parse( record[2] ),
                    Street1 = record[3],
                    Street2 = record[4],
                    City = record[5],
                    State = record[6],
                    Zip = record[7],
                    FavouriteColour = record[8],
                    FavouriteFood = record[9],
                    FavouriteSport = record[10],
                    CreatedOn = DateTime.Parse( record[11] ),
                    IsActive = bool.Parse( record[12] )
                };
                people.Add( person );
            }
        }

        /// <summary>
        ///     A person with somewhere to put the record number. Separate from <see cref="Person" /> so that the
        ///     benchmarks which do not ask for one are measuring the same entity they always were.
        /// </summary>
        public class NumberedPerson : Person
        {
            public int RecordNumber { get; set; }
        }

        // CsvHelper 34 generates its mapping at compile time: a record type must carry this attribute and
        // be partial, and there is no reflection fallback. FlatFiles ignores the attribute.
        [CsvHelper.CsvRecord]
        public partial class Person
        {
            public string FirstName { get; set; } = string.Empty;

            public string LastName { get; set; } = string.Empty;

            public int Age { get; set; }

            public string Street1 { get; set; } = string.Empty;

            public string Street2 { get; set; } = string.Empty;

            public string City { get; set; } = string.Empty;

            public string State { get; set; } = string.Empty;

            public string Zip { get; set; } = string.Empty;

            public string FavouriteColour { get; set; } = string.Empty;

            public string FavouriteFood { get; set; } = string.Empty;

            public string FavouriteSport { get; set; } = string.Empty;

            public DateTime? CreatedOn { get; set; }

            public bool IsActive { get; set; }
        }

        public class FieldPerson
        {
            public string FirstName = string.Empty;
            public string LastName = string.Empty;
            public int Age;
            public string Street1 = string.Empty;
            public string Street2 = string.Empty;
            public string City = string.Empty;
            public string State = string.Empty;
            public string Zip = string.Empty;
            public string FavouriteColour = string.Empty;
            public string FavouriteFood = string.Empty;
            public string FavouriteSport = string.Empty;
            public DateTime? CreatedOn;
            public bool IsActive;
        }
    }
}
