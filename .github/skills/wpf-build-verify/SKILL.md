---
name: wpf-build-verify
description: Build the WPF project with dotnet after code changes and immediately resolve XAML and compiler errors.
---

# Verify WPF builds after changes

Run this workflow after every C# or XAML code change. Do not consider an implementation complete while the affected project fails to build.

1. From the repository root, identify the intended solution (`.sln`/`.slnx`) or WPF project (`.csproj`). If there is a single solution, build it:

   ```powershell
   dotnet build
   ```

   If the repository has multiple independent solutions or projects, build the one containing the changed code:

   ```powershell
   dotnet build 'path\to\VibeSee.csproj'
   ```

2. Read the full build output and address the first actionable error. For XAML errors, inspect the referenced file and line, including resource keys, namespaces, bindings, and generated partial-class declarations. For C# compiler errors, correct the type, API use, nullability, or project reference at its source.
3. Re-run the same `dotnet build` command after each coherent fix. Continue until the build succeeds; do not suppress a real error, delete unrelated functionality, or report success based only on a partial build.
4. Report the exact build command and final result. If the build is blocked by a missing SDK, restore failure, or unrelated pre-existing error, state the blocker and its evidence explicitly.
