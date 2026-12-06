using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace QueryTree.Engine.Tests
{
    /// <summary>Query JSON stores enums as numeric strings ("1"); numbers are accepted too.</summary>
    public class EngineJsonTests
    {
        [Fact]
        public void EnumsReadFromNumbersAndNumericStrings()
        {
            var functions = EngineJson.Deserialize<List<AggregationFunction>>("[1, \"2\", \"Median\"]");

            Assert.Equal(new[] { AggregationFunction.Count, AggregationFunction.Total, AggregationFunction.Median }, functions);
        }

        [Fact]
        public void EnumsAreWrittenAsNumericStrings()
        {
            var json = JsonSerializer.Serialize(new[] { JoinType.Cross, JoinType.Inner }, EngineJson.Options);

            Assert.Equal("[\"4\",\"0\"]", json);
        }

        [Fact]
        public void OtherTokensAreRejected()
        {
            Assert.Throws<JsonException>(() => EngineJson.Deserialize<List<FilterOperator>>("[true]"));
        }
    }
}
