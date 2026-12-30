namespace AgentHarness.Domain;

/// <summary>Stable names used in calls to built-in tools.</summary>
public static class BuiltinToolNames
{
    /// <summary>Creates the checklist.</summary>
    public const string CreatePlan = "create_plan";

    /// <summary>Advances the checklist.</summary>
    public const string CompleteStep = "complete_step";

    /// <summary>Records a blocker that prevents further work.</summary>
    public const string BlockPlan = "block_plan";

    /// <summary>Replaces unfinished work.</summary>
    public const string AmendPlan = "amend_plan";

    /// <summary>Wire name for the search_tools tool.</summary>
    public const string SearchTools = "search_tools";

    /// <summary>Wire name for the search_skills tool.</summary>
    public const string SearchSkills = "search_skills";

    /// <summary>Wire name for the load_skill tool.</summary>
    public const string LoadSkill = "load_skill";

    /// <summary>Wire name for the read_file tool.</summary>
    public const string ReadFile = "read_file";

    /// <summary>Wire name for the write_file tool.</summary>
    public const string WriteFile = "write_file";

    /// <summary>Wire name for the edit_file tool.</summary>
    public const string EditFile = "edit_file";

    /// <summary>Wire name for the list_directory tool.</summary>
    public const string ListDirectory = "list_directory";

    /// <summary>Wire name for the search_content tool.</summary>
    public const string SearchContent = "search_content";

    /// <summary>Wire name for the run_command tool.</summary>
    public const string RunCommand = "run_command";

    /// <summary>Wire name for the get_output tool.</summary>
    public const string GetOutput = "get_output";

    /// <summary>Identifies the checklist operations reserved for the runtime.</summary>
    public static bool IsPlan(string name)
    {
        bool planning = name is CreatePlan or CompleteStep or AmendPlan;

        bool reserved = planning || name == BlockPlan;

        return reserved;
    }
}
