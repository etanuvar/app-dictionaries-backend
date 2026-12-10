using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using static AppDictionaries.UnitTests.TestData;

namespace AppDictionaries.UnitTests.Domain;

public sealed class ApplyImportTests
{
    [Fact]
    public void Import_adds_updates_and_removes_by_code_preserving_keys()
    {
        var d = NewDictionary(sourceType: DictionarySourceType.Imported);
        Assert.True(d.ApplyImport([Entry("A"), Entry("B")], "system", Now));
        d.Publish(null, null, null, "system", Now);
        var keyA = d.PublishedVersion!.Entries.Single(e => e.Code == "A").EntryKey;

        Assert.True(d.ApplyImport([Entry("A", "A2"), Entry("C")], "system", Now));
        var draft = d.Draft!;
        Assert.Equal(keyA, draft.Entries.Single(e => e.Code == "A").EntryKey);
        Assert.DoesNotContain(draft.Entries, e => e.Code == "B");
        Assert.Equal(VersionBump.Major, d.CalculateRequiredBump());
    }

    [Fact]
    public void Identical_import_reports_no_changes()
    {
        var d = NewDictionary(sourceType: DictionarySourceType.Imported);
        d.ApplyImport([Entry("A")], "system", Now);
        Assert.False(d.ApplyImport([Entry("A")], "system", Now));
    }

    [Fact]
    public void Duplicate_codes_in_source_are_rejected()
    {
        var d = NewDictionary(sourceType: DictionarySourceType.Imported);
        var ex = Assert.Throws<DomainException>(() => d.ApplyImport([Entry("A"), Entry("a")], "system", Now));
        Assert.Equal("import.duplicate_codes", ex.Code);
    }
}

public sealed class ImportSourceTests
{
    [Fact]
    public void Configure_validates_provider_and_cron()
    {
        var source = ImportSource.Create(Guid.NewGuid(), "http-json", "", "", " */15 * * * * ", ImportPublishMode.AutoPublish, true, Now);
        Assert.Equal("*/15 * * * *", source.CronExpression);
        Assert.Equal("{}", source.ConfigurationJson);
        Assert.Single(source.DomainEvents, e => e is ImportSourceConfigured c && c.CronExpression == "*/15 * * * *");

        Assert.Throws<DomainException>(() => source.Configure("", "{}", "{}", "* * * * *", ImportPublishMode.AutoPublish, true, Now));
        Assert.Equal("import.cron_invalid",
            Assert.Throws<DomainException>(() => source.Configure("x", "{}", "{}", "co 5 minut", ImportPublishMode.AutoPublish, true, Now)).Code);
        Assert.Throws<DomainException>(() => source.Configure("x", "{}", "{}", "", ImportPublishMode.AutoPublish, true, Now));
        source.Configure("x", "{}", "{}", "0 */5 * * * *", ImportPublishMode.LeaveDraft, false, Now);
        Assert.False(source.IsEnabled);
    }

    [Fact]
    public void Completed_and_failed_runs_are_recorded()
    {
        var source = ImportSource.Create(Guid.NewGuid(), "http-json", "{}", "{}", "0 * * * *", ImportPublishMode.LeaveDraft, true, Now);
        var run = source.StartRun(Now);
        Assert.Equal(ImportRunStatus.Running, run.Status);

        source.Complete(run, ImportRunStatus.Succeeded, 1, 2, 3, "1.1.0", Now);
        Assert.Equal(ImportRunStatus.Succeeded, source.LastStatus);
        Assert.Equal(Now, source.LastRunAt);
        Assert.Equal((1, 2, 3), (run.Added, run.Updated, run.Removed));

        var failed = source.StartRun(Now);
        source.Fail(failed, new string('x', 5000), Now);
        Assert.Equal(ImportRunStatus.Failed, failed.Status);
        Assert.Equal(4000, failed.Error!.Length);
        Assert.Contains(source.DomainEvents, e => e is ImportFailed);
    }
}
