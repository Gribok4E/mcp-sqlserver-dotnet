using McpSqlServer.Execution;

namespace McpSqlServer.UnitTests;

public sealed class PlanParserTests
{
    private const string Xml = """
        <ShowPlanXML xmlns="http://schemas.microsoft.com/sqlserver/2004/07/showplan" Version="1.564">
          <BatchSequence><Batch><Statements>
            <StmtSimple StatementText="SELECT ..." StatementSubTreeCost="0.0452" StatementEstRows="12.5">
              <QueryPlan>
                <MissingIndexes>
                  <MissingIndexGroup Impact="87.5">
                    <MissingIndex Database="[HarborBikes]" Schema="[rental]" Table="[Rentals]">
                      <ColumnGroup Usage="EQUALITY"><Column Name="[BikeId]" ColumnId="3" /></ColumnGroup>
                      <ColumnGroup Usage="INEQUALITY"><Column Name="[StartedAt]" ColumnId="7" /></ColumnGroup>
                      <ColumnGroup Usage="INCLUDE"><Column Name="[Cost]" ColumnId="9" /></ColumnGroup>
                    </MissingIndex>
                  </MissingIndexGroup>
                </MissingIndexes>
                <Warnings><PlanAffectingConvert ConvertIssue="Cardinality Estimate" Expression="x" /></Warnings>
                <RelOp NodeId="0" PhysicalOp="Nested Loops" LogicalOp="Inner Join" EstimateRows="12.5" EstimatedTotalSubtreeCost="0.0452">
                  <OutputList />
                  <NestedLoops Optimized="0">
                    <RelOp NodeId="1" PhysicalOp="Clustered Index Scan" LogicalOp="Clustered Index Scan" EstimateRows="12" EstimatedTotalSubtreeCost="0.0033">
                      <OutputList />
                      <IndexScan Ordered="0">
                        <Object Database="[HarborBikes]" Schema="[rental]" Table="[Stations]" Index="[PK_Stations]" Alias="[s]" />
                      </IndexScan>
                    </RelOp>
                    <RelOp NodeId="2" PhysicalOp="Index Seek" LogicalOp="Index Seek" EstimateRows="1.04" EstimatedTotalSubtreeCost="0.04">
                      <OutputList />
                      <IndexScan Ordered="1">
                        <Object Database="[HarborBikes]" Schema="[rental]" Table="[Bikes]" Index="[IX_Bikes_HomeStationId]" />
                      </IndexScan>
                    </RelOp>
                  </NestedLoops>
                </RelOp>
              </QueryPlan>
            </StmtSimple>
          </Statements></Batch></BatchSequence>
        </ShowPlanXML>
        """;

    [Fact]
    public void Operators_are_listed_from_the_root_with_their_depth()
    {
        var plan = PlanParser.Parse(Xml);

        Assert.Equal(0.0452, plan.EstimatedCost);
        Assert.Equal(12.5, plan.EstimatedRows);
        Assert.Collection(
            plan.Operators,
            root =>
            {
                Assert.Equal(0, root.Depth);
                Assert.Equal("Nested Loops", root.Operator);
                Assert.Equal("Inner Join", root.LogicalOperation);
                Assert.Null(root.Object);
            },
            scan =>
            {
                Assert.Equal(1, scan.Depth);
                Assert.Equal("Clustered Index Scan", scan.Operator);
                Assert.Equal("rental.Stations (PK_Stations)", scan.Object);
                Assert.Equal(12, scan.EstimatedRows);
            },
            seek =>
            {
                Assert.Equal(1, seek.Depth);
                Assert.Equal("rental.Bikes (IX_Bikes_HomeStationId)", seek.Object);
                Assert.Equal(0.04, seek.EstimatedCost);
            });
    }

    [Fact]
    public void Missing_indexes_and_warnings_are_listed()
    {
        var plan = PlanParser.Parse(Xml);

        var missing = Assert.Single(plan.MissingIndexes);
        Assert.Equal("rental.Rentals", missing.Table);
        Assert.Equal(87.5, missing.Impact);
        Assert.Equal(["BikeId"], missing.EqualityColumns);
        Assert.Equal(["StartedAt"], missing.InequalityColumns);
        Assert.Equal(["Cost"], missing.IncludedColumns);
        Assert.Equal(["PlanAffectingConvert"], plan.Warnings);
    }

    [Fact]
    public void A_plan_with_too_many_operators_is_cut_and_says_so()
    {
        var count = PlanParser.MaxOperators + 5;
        var operators = string.Concat(Enumerable.Repeat("""<RelOp PhysicalOp="Sort" LogicalOp="Sort"><Sort>""", count))
            + string.Concat(Enumerable.Repeat("</Sort></RelOp>", count));
        var xml = $"""
            <ShowPlanXML xmlns="http://schemas.microsoft.com/sqlserver/2004/07/showplan">
              <BatchSequence><Batch><Statements><StmtSimple><QueryPlan>{operators}</QueryPlan></StmtSimple></Statements></Batch></BatchSequence>
            </ShowPlanXML>
            """;

        var plan = PlanParser.Parse(xml);

        Assert.Equal(PlanParser.MaxOperators, plan.Operators.Count);
        Assert.Contains(PlanParser.OperatorsCut, plan.Warnings);
    }

    [Fact]
    public void A_plan_without_operators_gives_an_empty_result()
    {
        var plan = PlanParser.Parse("""<ShowPlanXML xmlns="http://schemas.microsoft.com/sqlserver/2004/07/showplan" />""");

        Assert.Empty(plan.Operators);
        Assert.Equal(0, plan.EstimatedCost);
    }
}
