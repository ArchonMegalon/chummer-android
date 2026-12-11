Run these checks from the repository root with .NET 10. They compile and execute
the production dose display, drug-dose panel partial, skill text and localization
sources using small modeled DTO/UI signatures. They do not execute Core, MAUI or
an Android compiler, and need no NuGet packages.

```bash
export DOTNET_CLI_HOME="$PWD/.tmp/dose-play-dotnet"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_NOLOGO=1
export DOTNET_PROCESSOR_COUNT=1 DOTNET_GCHeapHardLimit=0x10000000
project=tests/Chummer.Android.Sr5DrugDosePlay.Tests/Chummer.Android.Sr5DrugDosePlay.Tests.csproj
dotnet restore "$project" --configfile tests/Chummer.Android.Sr5DrugDosePlay.Tests/NuGet.Config --disable-parallel
dotnet run --no-restore --project "$project" -p:DoseContractShape=New -p:UseSharedCompilation=false
dotnet run --no-restore --project "$project" -p:DoseContractShape=Legacy -p:UseSharedCompilation=false
dotnet run --no-restore --project "$project" -p:DoseContractShape=New -p:ChummerCoreEngineRoot="$PWD/.tmp/no-core-source" -p:UseSharedCompilation=false
```

The New fixture models the consumed Core #192 contract at
`1620aaa80e63b82c9e56bea9cc34032f652ff398`; Legacy omits both the tolerance
member and type. Coverage includes accepted/missing/refused evidence, verbatim
Core reasons, unavailable limits/pools, zero values, specializations, unchanged
source objects, review-only/no-dose/no-projection paths, stale receipts without
active authority, EN/DE/ES text and actual native row selectors.

Both native projects import `eng/DrugDosePlaySourceBinding.props` after selecting
`ChummerCoreEngineRoot`. It defines exactly
`CHUMMER_CORE_DRUG_DOSE_SOCIAL_TOLERANCE` when the selected
`Chummer.Contracts/Characters/CharacterSheetDerivedSection.cs` declares
`CharacterSheetDrugDoseTolerance? DrugDoseSocialTolerance`. An older, absent or
package-only source selection uses the fallback. The existing
`CHUMMER_CORE_DRUG_DOSE_REVIEW` and `CHUMMER_CORE_DRUG_DOSE_TABLE_RULING` admission
stays unchanged; neither implies wound support. Even with the new macro, each
runtime projection must supply accepted, source-bound evidence without a refusal
before the UI confirms wound adjustments. Core still supplies all totals and
decides action/Edge eligibility.

For Git-sparse Core sources, materialize that exact contract file into a private
source root with `git show REV:Chummer.Contracts/Characters/CharacterSheetDerivedSection.cs`.
Run the New check with `-p:ChummerCoreEngineRoot=/absolute/private/core-192` and
Legacy with the pre-#192 source root. These exercise the same MSBuild selection
against actual source text while retaining modeled compile-time DTOs. Inspect
selection without compiling using:

```bash
dotnet msbuild "$project" -p:DoseContractShape=New -p:ChummerCoreEngineRoot=/absolute/private/core-192 -getProperty:DefineConstants
```

A standalone C# host that does not import the props must define
`CHUMMER_CORE_DRUG_DOSE_SOCIAL_TOLERANCE` only when compiling against that actual
contract. Leave it undefined for legacy contracts; the production source then
references no tolerance type/member. Do not force this macro based on a recipe
name, phase label, lifecycle storage or table-ruling support.
