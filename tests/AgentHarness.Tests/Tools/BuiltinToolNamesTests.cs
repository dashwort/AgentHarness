using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class BuiltinToolNamesTests
{
    [Fact]
    public void TaskNamesMatchWireContract()
    {
        string[] actual = [TaskToolNames.Read, TaskToolNames.Write, TaskToolNames.List];

        string[] expected = ["task_read", "task_write", "task_list"];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NamesMatchWireContract()
    {
        string[] actual = [
            BuiltinToolNames.SearchTools, BuiltinToolNames.SearchSkills, BuiltinToolNames.LoadSkill,
            BuiltinToolNames.ReadFile, BuiltinToolNames.WriteFile,
            BuiltinToolNames.EditFile, BuiltinToolNames.ListDirectory, BuiltinToolNames.SearchContent,
            BuiltinToolNames.RunCommand, BuiltinToolNames.GetOutput
        ];

        string[] expected = [
            "search_tools", "search_skills", "load_skill", "read_file", "write_file",
            "edit_file", "list_directory", "search_content", "run_command", "get_output"
        ];

        Assert.Equal(expected, actual);
    }
}
