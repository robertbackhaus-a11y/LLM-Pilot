using Xunit;

// ST03 verification: several test classes mutate process-global language/culture state
// (Strings.Set -> Format.SetLanguage). Observed once: FormatTests.Switching_The_Ui_Language_
// Switches_The_Number_Culture failed in a full parallel run while passing in isolation.
// Disabling test parallelization makes `dotnet test` deterministic (suite still runs in ~4 s).
[assembly: CollectionBehavior(DisableTestParallelization = true)]
