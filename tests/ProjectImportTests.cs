using Editor;
using Xunit;

namespace IkemenMediaEditor.Tests;

/// <summary>Import from Project numbering: clashes and where each picked item goes</summary>
public class ProjectImportTests
{
    private static readonly List<(int, int)> Target = [(0, 0), (0, 1), (0, 2), (5, 0)];

    [Fact]
    public void FreeNumbersAreAddedAsTheyAre()
    {
        var steps = ProjectImport.Plan([(0, 3), (7, 1)], Target, ImportConflictChoice.Skip);
        List<ProjectImport.Step> expected = [new(ProjectImport.StepKind.Add, 0, 3), new(ProjectImport.StepKind.Add, 7, 1)];
        Assert.Equal(expected, steps);
    }

    [Fact]
    public void ClashesListTakenAndRepeatedKeysOnceInPickOrder()
    {
        var clashes = ProjectImport.Clashes([(5, 0), (9, 9), (0, 1), (9, 9), (5, 0)], Target);
        List<(int, int)> expected = [(5, 0), (0, 1), (9, 9)];
        Assert.Equal(expected, clashes);
    }

    [Fact]
    public void SkipLeavesTakenNumbersAlone()
    {
        var steps = ProjectImport.Plan([(0, 1)], Target, ImportConflictChoice.Skip);
        Assert.Equal(ProjectImport.StepKind.Skip, Assert.Single(steps).Kind);
    }

    [Fact]
    public void OverwriteKeepsTheNumber()
    {
        var steps = ProjectImport.Plan([(0, 1)], Target, ImportConflictChoice.Overwrite);
        Assert.Equal(new ProjectImport.Step(ProjectImport.StepKind.Overwrite, 0, 1), Assert.Single(steps));
    }

    [Fact]
    public void OverwriteKeepsTheLastOfARepeatedNumber()
    {
        // 0,1 is taken and 9,9 is free: the same rule applies to both
        var steps = ProjectImport.Plan([(0, 1), (9, 9), (0, 1), (9, 9)], Target, ImportConflictChoice.Overwrite);
        List<ProjectImport.Step> expected =
        [
            new(ProjectImport.StepKind.Skip, 0, 1, Repeated: true),
            new(ProjectImport.StepKind.Skip, 9, 9, Repeated: true),
            new(ProjectImport.StepKind.Overwrite, 0, 1),
            new(ProjectImport.StepKind.Add, 9, 9),
        ];
        Assert.Equal(expected, steps);
    }

    [Fact]
    public void KeepBothTakesTheNextFreeNumberInTheSameGroup()
    {
        // 0,1 and 0,2 both clash: the first takes 0,3, the second the next one after that
        var steps = ProjectImport.Plan([(0, 1), (0, 2), (5, 0)], Target, ImportConflictChoice.KeepBoth);
        List<ProjectImport.Step> expected =
        [
            new(ProjectImport.StepKind.Add, 0, 3),
            new(ProjectImport.StepKind.Add, 0, 4),
            new(ProjectImport.StepKind.Add, 5, 1),
        ];
        Assert.Equal(expected, steps);
    }

    [Fact]
    public void KeepBothAvoidsNumbersAddedEarlierInTheSameImport()
    {
        var steps = ProjectImport.Plan([(0, 3), (0, 1)], Target, ImportConflictChoice.KeepBoth);
        Assert.Equal(new ProjectImport.Step(ProjectImport.StepKind.Add, 0, 4), steps[1]);
    }

    [Fact]
    public void KeepBothLeavesNumbersOfOtherPickedItemsAlone()
    {
        // 0,3 is free and picked too: the clashing 0,1 skips past it, and 0,3 keeps its number
        var steps = ProjectImport.Plan([(0, 1), (0, 3)], Target, ImportConflictChoice.KeepBoth);
        List<ProjectImport.Step> expected = [new(ProjectImport.StepKind.Add, 0, 4), new(ProjectImport.StepKind.Add, 0, 3)];
        Assert.Equal(expected, steps);
    }

    [Fact]
    public void KeepBothCountsPast65535WhenTheMaximumAllowsIt()
    {
        var step = Assert.Single(ProjectImport.Plan([(0, 70000)], [(0, 70000)], ImportConflictChoice.KeepBoth, int.MaxValue));
        Assert.Equal(new ProjectImport.Step(ProjectImport.StepKind.Add, 0, 70001), step);
    }

    [Fact]
    public void KeepBothWrapsAfterTheHighestNumber()
    {
        var step = Assert.Single(ProjectImport.Plan([(0, int.MaxValue)], [(0, int.MaxValue)], ImportConflictChoice.KeepBoth, int.MaxValue));
        Assert.Equal(new ProjectImport.Step(ProjectImport.StepKind.Add, 0, 0), step);
    }

    [Fact]
    public void KeepBothSkipsWhenTheGroupIsFull()
    {
        var full = Enumerable.Range(0, 65536).Select(i => (3, i)).ToList();
        var step = Assert.Single(ProjectImport.Plan([(3, 10)], full, ImportConflictChoice.KeepBoth));
        Assert.Equal(ProjectImport.StepKind.Skip, step.Kind);
        Assert.True(step.GroupFull);
    }
}
