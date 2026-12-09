using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using FlatFiles.TypeMapping;

namespace FlatFiles.Benchmark
{
    // Partial because the CsvHelper generator requires every type containing a record to be partial.
    public partial class RealWorldCsvTester
    {
        // CsvHelper 34 generates the mapping at compile time. The fluent class map this used before, with
        // Context.AutoMap and Map( x => x.Property ).Name( "Column" ), no longer exists. The column names
        // are now [CsvColumn] attributes on SampleData.
        [Benchmark]
        public void RunCsvHelper()
        {
            var directory = Path.GetDirectoryName( Assembly.GetExecutingAssembly().Location );
            var path = Path.Combine( directory!, "TestFiles", "SampleData.csv" );
            using var stream = File.OpenRead( path );
            using var textReader = new StreamReader( stream );
            using var csvReader = CsvHelper.CsvReader.Create( textReader,
                new CsvHelper.CsvReaderOptions { FormatProvider = CultureInfo.InvariantCulture, HasHeader = true },
                true );
            var people = new List<SampleData>();
            foreach (var record in csvReader.GetRecords<SampleData>())
            {
                people.Add( record );
            }
        }

        [Benchmark]
        public void RunFlatFiles()
        {
            var mapper = DelimitedTypeMapper.Define<SampleData>();
            mapper.Property( x => x.YearStart ).ColumnName( "YearStart" );
            mapper.Property( x => x.YearEnd ).ColumnName( "YearEnd" );
            mapper.Property( x => x.LocationAbbreviation ).ColumnName( "LocationAbbr" );
            mapper.Property( x => x.LocationDescription ).ColumnName( "LocationDesc" );
            mapper.Property( x => x.DataSource ).ColumnName( "DataSource" );
            mapper.Property( x => x.Topic ).ColumnName( "Topic" );
            mapper.Property( x => x.Question ).ColumnName( "Question" );
            mapper.Property( x => x.Response ).ColumnName( "Response" );
            mapper.Property( x => x.DataValueUnit ).ColumnName( "DataValueUnit" );
            mapper.Property( x => x.DataValueType ).ColumnName( "DataValueType" );
            mapper.Property( x => x.DataValue ).ColumnName( "DataValue" );
            mapper.Property( x => x.AlternativeDataValue ).ColumnName( "DataValueAlt" );
            mapper.Property( x => x.DataValueFootnoteSymbol ).ColumnName( "DataValueFootnoteSymbol" );
            mapper.Property( x => x.DataValueFootnote ).ColumnName( "DatavalueFootnote" );
            mapper.Property( x => x.LowConfidenceLimit ).ColumnName( "LowConfidenceLimit" );
            mapper.Property( x => x.HighConfidenceLimit ).ColumnName( "HighConfidenceLimit" );
            mapper.Property( x => x.StratificationCategory1 ).ColumnName( "StratificationCategory1" );
            mapper.Property( x => x.Stratification1 ).ColumnName( "Stratification1" );
            mapper.Property( x => x.StratificationCategory2 ).ColumnName( "StratificationCategory2" );
            mapper.Property( x => x.Stratification2 ).ColumnName( "Stratification2" );
            mapper.Property( x => x.StratificationCategory3 ).ColumnName( "StratificationCategory3" );
            mapper.Property( x => x.Stratification3 ).ColumnName( "Stratification3" );
            mapper.Property( x => x.GeoLocation ).ColumnName( "GeoLocation" );
            mapper.Property( x => x.ResponseId ).ColumnName( "ResponseID" );
            mapper.Property( x => x.LocationId ).ColumnName( "LocationID" );
            mapper.Property( x => x.TopicId ).ColumnName( "TopicID" );
            mapper.Property( x => x.QuestionId ).ColumnName( "QuestionID" );
            mapper.Property( x => x.DataValueTypeId ).ColumnName( "DataValueTypeID" );
            mapper.Property( x => x.StratificationCategoryId1 ).ColumnName( "StratificationCategoryID1" );
            mapper.Property( x => x.StratificationId1 ).ColumnName( "StratificationID1" );
            mapper.Property( x => x.StratificationCategoryId2 ).ColumnName( "StratificationCategoryID2" );
            mapper.Property( x => x.StratificationId2 ).ColumnName( "StratificationID2" );
            mapper.Property( x => x.StratificationCategoryId3 ).ColumnName( "StratificationCategoryID3" );
            mapper.Property( x => x.StratificationId3 ).ColumnName( "StratificationID3" );

            var directory = Path.GetDirectoryName( Assembly.GetExecutingAssembly().Location );
            var path = Path.Combine( directory!, "TestFiles", "SampleData.csv" );
            using var stream = File.OpenRead( path );
            using var textReader = new StreamReader( stream );
            _ = mapper.Read( textReader, new DelimitedOptions { IsFirstRecordSchema = true } ).ToArray();
        }

        // Internal rather than private: the CsvHelper generator refuses a record type that the rest of
        // the assembly cannot reach (CSVH004).
        [CsvHelper.CsvRecord]
        internal partial class SampleData
        {
            [CsvHelper.CsvColumn( "YearStart" )]
            public int YearStart { get; set; }

            [CsvHelper.CsvColumn( "YearEnd" )]
            public int YearEnd { get; set; }

            [CsvHelper.CsvColumn( "LocationAbbr" )]
            public string LocationAbbreviation { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "LocationDesc" )]
            public string LocationDescription { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataSource" )]
            public string DataSource { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Topic" )]
            public string Topic { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Question" )]
            public string Question { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Response" )]
            public string Response { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataValueUnit" )]
            public string DataValueUnit { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataValueType" )]
            public string DataValueType { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataValue" )]
            public string DataValue { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataValueAlt" )]
            public decimal? AlternativeDataValue { get; set; }

            [CsvHelper.CsvColumn( "DataValueFootnoteSymbol" )]
            public string DataValueFootnoteSymbol { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DatavalueFootnote" )]
            public string DataValueFootnote { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "LowConfidenceLimit" )]
            public decimal? LowConfidenceLimit { get; set; }

            [CsvHelper.CsvColumn( "HighConfidenceLimit" )]
            public decimal? HighConfidenceLimit { get; set; }

            [CsvHelper.CsvColumn( "StratificationCategory1" )]
            public string StratificationCategory1 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Stratification1" )]
            public string Stratification1 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationCategory2" )]
            public string StratificationCategory2 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Stratification2" )]
            public string Stratification2 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationCategory3" )]
            public string StratificationCategory3 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "Stratification3" )]
            public string Stratification3 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "GeoLocation" )]
            public string GeoLocation { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "ResponseID" )]
            public string ResponseId { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "LocationID" )]
            public string LocationId { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "TopicID" )]
            public string TopicId { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "QuestionID" )]
            public string QuestionId { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "DataValueTypeID" )]
            public string DataValueTypeId { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationCategoryID1" )]
            public string StratificationCategoryId1 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationID1" )]
            public string StratificationId1 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationCategoryID2" )]
            public string StratificationCategoryId2 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationID2" )]
            public string StratificationId2 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationCategoryID3" )]
            public string StratificationCategoryId3 { get; set; } = string.Empty;

            [CsvHelper.CsvColumn( "StratificationID3" )]
            public string StratificationId3 { get; set; } = string.Empty;
        }
    }
}
