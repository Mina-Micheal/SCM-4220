namespace ServiceA.Configuration;

/// <summary>
/// Values read from assignment-config.json. Nothing in the business rules
/// hard-codes the seat limit or the course list; change the file and restart.
/// </summary>
public sealed class AssignmentConfig
{
    public int AssignmentNumber { get; set; }

    public string Project { get; set; } = "";

    /// <summary>Business rule: one enrolment may take at most this many seats.</summary>
    public int MaxSeatsPerEnrolment { get; set; }

    public List<ResourceSeed> Resources { get; set; } = [];
}

/// <summary>
/// One course (resource). InitialCapacity is the seat pool Service B will own
/// from phase 2. Phase 1 records it so the seed data is already in place.
/// </summary>
public sealed class ResourceSeed
{
    public string ResourceId { get; set; } = "";

    public int InitialCapacity { get; set; }
}

public static class AssignmentConfigLoader
{
    public static AssignmentConfig Load(WebApplicationBuilder builder)
    {
        var path = ResolvePath(builder);
        // Later sources override earlier ones, so this file wins over appsettings.
        builder.Configuration.AddJsonFile(path, optional: false, reloadOnChange: false);

        var config = builder.Configuration.Get<AssignmentConfig>()
            ?? throw new InvalidOperationException($"Could not bind {path}.");

        EnsureValid(config);
        return config;
    }

    private static string ResolvePath(WebApplicationBuilder builder)
    {
        var candidates = new[]
        {
            Path.Combine(builder.Environment.ContentRootPath, "assignment-config.json"),
            Path.Combine(AppContext.BaseDirectory, "assignment-config.json")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException(
            "assignment-config.json was not found next to the project or the build output.",
            candidates[0]);
    }

    private static void EnsureValid(AssignmentConfig config)
    {
        if (config.AssignmentNumber <= 0)
            throw new InvalidOperationException("assignmentNumber must be a positive number.");

        if (string.IsNullOrWhiteSpace(config.Project))
            throw new InvalidOperationException("project must be set in assignment-config.json.");

        if (config.MaxSeatsPerEnrolment < 1)
            throw new InvalidOperationException("maxSeatsPerEnrolment must be at least 1.");

        if (config.Resources is null || config.Resources.Count == 0)
            throw new InvalidOperationException("assignment-config.json must list at least one resource.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var resource in config.Resources)
        {
            if (string.IsNullOrWhiteSpace(resource.ResourceId))
                throw new InvalidOperationException("Every resource needs a resourceId.");

            if (resource.InitialCapacity < 1)
                throw new InvalidOperationException(
                    $"Resource '{resource.ResourceId}' needs a positive initialCapacity.");

            if (!seen.Add(resource.ResourceId))
                throw new InvalidOperationException($"Duplicate resourceId '{resource.ResourceId}'.");
        }
    }
}
