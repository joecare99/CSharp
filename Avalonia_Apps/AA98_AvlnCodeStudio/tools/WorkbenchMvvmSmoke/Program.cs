using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using AA98_AxamlDesigner.Host.ViewModels;
using AA98_AvlnCodeStudio.AxamlDesigner.UI.Views;
using AA98_AvlnCodeStudio.Model.Workspaces;
using AA98_AvlnCodeStudio.UI;
using AA98_AvlnCodeStudio.UI.Services;
using AA98_AvlnCodeStudio.UI.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

internal static class Program
{
    private static string s_root = null!;
    private static string s_repositoryRoot = null!;
    private static bool s_referenceOnly;
    private static bool s_importsOnly;

    [STAThread]
    private static int Main(string[] args)
    {
        s_referenceOnly = args.Contains("--reference-only", StringComparer.Ordinal);
        s_importsOnly = args.Contains("--imports-only", StringComparer.Ordinal);
        args = args.Where(argument => argument != "--reference-only" && argument != "--imports-only").ToArray();
        s_repositoryRoot = Directory.GetCurrentDirectory();
        string? retainedFixture = Environment.GetEnvironmentVariable("AA98_WORKBENCH_SMOKE_FIXTURE_ROOT");
        s_root = string.IsNullOrWhiteSpace(retainedFixture)
            ? Path.Combine(s_repositoryRoot, $"AvlnWorkbenchMvvm-{Guid.NewGuid():N}")
            : Path.GetFullPath(retainedFixture);
        if (Directory.Exists(s_root) || File.Exists(s_root))
        {
            throw new IOException($"The smoke fixture root already exists: {s_root}");
        }
        Directory.CreateDirectory(s_root);
        try
        {
            Environment.SetEnvironmentVariable("AVALONIA_TELEMETRY_OPTOUT", "1");
            Environment.SetEnvironmentVariable("CONFIG_ROOT", Path.Combine(s_root, "config"));
            Environment.SetEnvironmentVariable("AVLN_CONFIG_GROUP_ROOT", null);
            Environment.SetEnvironmentVariable("AVLN_CONFIG_GROUP_ID", null);

            string fixtureDirectory = Path.Combine(s_root, "Fixture");
            Directory.CreateDirectory(fixtureDirectory);
            File.WriteAllText(
                Path.Combine(fixtureDirectory, "Directory.Build.props"),
                """
                <Project>
                  <PropertyGroup>
                    <BaseOutputPath>$(MSBuildThisFileDirectory)..\fixture-artifacts\bin\$(MSBuildProjectName)\</BaseOutputPath>
                    <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)..\fixture-artifacts\obj\$(MSBuildProjectName)\</BaseIntermediateOutputPath>
                  </PropertyGroup>
                </Project>
                """);
            string projectPath = Path.Combine(fixtureDirectory, "Sample.csproj");
            string axamlPath = Path.Combine(fixtureDirectory, "LoginView.axaml");
            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Avalonia" Version="12.1.5" />
                    <PackageReference Include="Avalonia.Controls.ColorPicker" Version="12.1.5" />
                    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" />
                    <Compile Include="..\Linked.cs" Link="Linked.cs" />
                  </ItemGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(s_root, "Linked.cs"), "namespace Sample; public class LinkedInput { }");
            File.WriteAllText(
                Path.Combine(fixtureDirectory, "LoginView.axaml.cs"),
                "using Avalonia.Controls; namespace Sample; public partial class LoginView : Window { }");
            File.WriteAllText(
                Path.Combine(fixtureDirectory, "ExistingView.axaml.cs"),
                "using Avalonia.Controls; namespace Sample; public partial class ExistingView : Window { public ExistingView() { DataContext = new ExistingViewModel(); } }");
            File.WriteAllText(
                Path.Combine(fixtureDirectory, "ExistingViewModel.cs"),
                """
                using CommunityToolkit.Mvvm.ComponentModel;
                namespace Sample;
                public partial class ExistingViewModel : ObservableObject
                {
                    // preserve
                }
                """);
            File.WriteAllText(
                Path.Combine(fixtureDirectory, "ExistingView.axaml"),
                """
                <Window xmlns="https://github.com/avaloniaui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                        xmlns:vm="using:Sample"
                        x:Class="Sample.ExistingView" x:DataType="vm:ExistingViewModel">
                  <StackPanel />
                </Window>
                """);
            File.WriteAllText(
                axamlPath,
                """
                <Window xmlns="https://github.com/avaloniaui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                        x:Class="Sample.LoginView">
                  <StackPanel>
                    <AutoCompleteBox x:Name="CityAutoCompleteBox" Text="Paris" />
                    <TextBox x:Name="UserNameTextBox" Text="Ada" />
                    <CheckBox x:Name="RememberMeCheckBox" IsChecked="True" CommandParameter="remember-me" />
                    <ToggleButton x:Name="PinnedToggleButton" Content="Pin" IsChecked="True" CommandParameter="pin" />
                    <RepeatButton x:Name="MoreRepeatButton" Content="More" CommandParameter="more" />
                    <ColorPicker x:Name="ThemeColorPicker" Color="#FF123456" />
                    <TabControl x:Name="SettingsTabControl" SelectedIndex="1">
                      <TabItem Header="General" />
                      <TabItem Header="Advanced" />
                    </TabControl>
                    <Menu>
                      <MenuItem x:Name="SaveMenuItem" Header="Save" CommandParameter="menu-save" />
                    </Menu>
                    <Button x:Name="SubmitButton" Content="Submit" CommandParameter="document-submit" />
                  </StackPanel>
                </Window>
                """);

            return AppBuilder.Configure<SmokeApplication>()
                .UsePlatformDetect()
                .AfterSetup(_ => Dispatcher.UIThread.Post(async () => await RunAsync(projectPath, axamlPath)))
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            SmokeApplication.Services?.Dispose();
            if (string.IsNullOrWhiteSpace(retainedFixture))
            {
                Directory.Delete(s_root, recursive: true);
            }
        }
    }

    private static async Task RunAsync(string projectPath, string axamlPath)
    {
        IClassicDesktopStyleApplicationLifetime desktop =
            (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        int exitCode = 0;
        try
        {
            if (s_importsOnly)
            {
                await VerifyBindingImportsAsync(
                    SmokeApplication.Services!.GetRequiredService<MainWindowViewModel>(),
                    desktop,
                    SmokeApplication.Services!.GetRequiredService<CSharpSyntaxDiagnosticService>());
                desktop.Shutdown();
                return;
            }
            if (s_referenceOnly)
            {
                MainWindowViewModel referenceWorkbench = SmokeApplication.Services!.GetRequiredService<MainWindowViewModel>();
                CSharpSyntaxDiagnosticService referenceService = SmokeApplication.Services!.GetRequiredService<CSharpSyntaxDiagnosticService>();
                await VerifyReferencedViewModelContextAsync(referenceWorkbench, referenceService);
                desktop.Shutdown();
                return;
            }

            await VerifyStandaloneBindingAsync();
            await BuildFixtureAsync(projectPath, restoreOnly: true);
            MainWindowViewModel workbench = SmokeApplication.Services!.GetRequiredService<MainWindowViewModel>();
            await workbench.OpenWorkspaceFileAsync(projectPath);
            Check(workbench.Workspace?.Projects.Count == 1, "The fixture project was not opened in the Workbench.");
            await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
            await WaitUntilAsync(
                () => workbench.GenerateAxamlMvvmCommand.CanExecute(null),
                "Workbench MVVM generation becoming available");

            string originalMarkup = """
                <Window xmlns="https://github.com/avaloniaui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                        x:Class="Sample.LoginView">
                  <StackPanel>
                    <AutoCompleteBox x:Name="CityAutoCompleteBox" Text="Paris" />
                    <TextBox x:Name="UserNameTextBox" Text="Ada" />
                    <CheckBox x:Name="RememberMeCheckBox" IsChecked="True" CommandParameter="remember-me" />
                    <ToggleButton x:Name="PinnedToggleButton" Content="Pin" IsChecked="True" CommandParameter="pin" />
                    <RepeatButton x:Name="MoreRepeatButton" Content="More" CommandParameter="more" />
                    <ColorPicker x:Name="ThemeColorPicker" Color="#FF123456" />
                    <TabControl x:Name="SettingsTabControl" SelectedIndex="1">
                      <TabItem Header="General" />
                      <TabItem Header="Advanced" />
                    </TabControl>
                    <Menu>
                      <MenuItem x:Name="SaveMenuItem" Header="Save" CommandParameter="menu-save" />
                    </Menu>
                    <Button x:Name="SubmitButton" Content="Submit" CommandParameter="document-submit" />
                  </StackPanel>
                </Window>
                """;
            string generatedViewModelPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "LoginViewViewModel.cs");
            Task generating = workbench.GenerateAxamlMvvmCommand.ExecuteAsync(null);
            WorkspaceFileChangeReviewDialog review = await WaitForReviewAsync(desktop, generating, workbench);
            Click(review, "Cancel");
            await generating.WaitAsync(TimeSpan.FromMinutes(2));
            Check(await File.ReadAllTextAsync(axamlPath) == originalMarkup && !File.Exists(generatedViewModelPath),
                "Cancelling the MVVM review changed the project files.");
            Check(!workbench.WorkspaceFileChangeService.CanUndo,
                "Cancelling the MVVM review unexpectedly recorded undo history.");
            Check(workbench.Editor.Text == originalMarkup, "Cancelling the MVVM review changed the open AXAML document.");

            generating = workbench.GenerateAxamlMvvmCommand.ExecuteAsync(null);
            review = await WaitForReviewAsync(desktop, generating, workbench);
            Click(review, "Apply 2 change(s)");
            await generating.WaitAsync(TimeSpan.FromMinutes(2));

            string generatedMarkup = await File.ReadAllTextAsync(axamlPath);
            string generatedViewModel = await File.ReadAllTextAsync(generatedViewModelPath);
            Check(generatedMarkup.Contains("Text=\"{Binding UserName, Mode=TwoWay}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the TextBox.");
            Check(generatedMarkup.Contains("Text=\"{Binding City, Mode=TwoWay}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the AutoCompleteBox.");
            Check(generatedMarkup.Contains("Command=\"{Binding SubmitCommand}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the Button command.");
            Check(generatedMarkup.Contains("CommandParameter=\"document-submit\"", StringComparison.Ordinal),
                "The approved proposal did not preserve the Button command parameter.");
            Check(generatedMarkup.Contains("Command=\"{Binding RememberMeCheckBoxCommand}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the CheckBox command.");
            Check(generatedMarkup.Contains("CommandParameter=\"remember-me\"", StringComparison.Ordinal),
                "The approved proposal did not preserve the CheckBox command parameter.");
            Check(generatedMarkup.Contains("IsChecked=\"{Binding Pinned, Mode=TwoWay}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the ToggleButton state.");
            Check(generatedMarkup.Contains("Command=\"{Binding PinnedToggleButtonCommand}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the ToggleButton command.");
            Check(generatedMarkup.Contains("CommandParameter=\"pin\"", StringComparison.Ordinal),
                "The approved proposal did not preserve the ToggleButton command parameter.");
            Check(generatedMarkup.Contains("Command=\"{Binding MoreCommand}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the RepeatButton command.");
            Check(generatedMarkup.Contains("CommandParameter=\"more\"", StringComparison.Ordinal),
                "The approved proposal did not preserve the RepeatButton command parameter.");
            Check(generatedMarkup.Contains("Command=\"{Binding SaveCommand}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the MenuItem command.");
            Check(generatedMarkup.Contains("CommandParameter=\"menu-save\"", StringComparison.Ordinal),
                "The approved proposal did not preserve the MenuItem command parameter.");
            Check(generatedMarkup.Contains("Color=\"{Binding Theme, Mode=TwoWay}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the ColorPicker.");
            Check(generatedMarkup.Contains("SelectedIndex=\"{Binding Settings, Mode=TwoWay}\"", StringComparison.Ordinal),
                "The approved proposal did not bind the TabControl selection.");
            Check(generatedViewModel.Contains("public partial string UserName { get; set; } = \"Ada\";", StringComparison.Ordinal),
                "The generated ViewModel did not preserve the TextBox's initial value.");
            Check(generatedViewModel.Contains("public partial string? City { get; set; } = \"Paris\";", StringComparison.Ordinal),
                "The generated ViewModel did not preserve the AutoCompleteBox's initial value.");
            Check(generatedViewModel.Contains("public partial bool? Pinned { get; set; } = true;", StringComparison.Ordinal),
                "The generated ViewModel did not preserve the ToggleButton's initial state.");
            Check(generatedViewModel.Contains(
                    "public partial global::Avalonia.Media.Color Theme { get; set; } = global::Avalonia.Media.Color.Parse(\"#FF123456\");",
                    StringComparison.Ordinal),
                "The generated ViewModel did not preserve the ColorPicker's initial color.");
            Check(generatedViewModel.Contains("public partial int Settings { get; set; } = 1;", StringComparison.Ordinal),
                    "The generated ViewModel did not preserve the selected tab index.");
            Check(generatedViewModel.Contains("private void Save(string? commandParameter)", StringComparison.Ordinal),
                "The generated ViewModel did not include the parameterized MenuItem command.");
            Check(generatedViewModel.Contains("private void Submit(string? commandParameter)", StringComparison.Ordinal),
                "The generated ViewModel did not include the parameterized Button command.");
            Check(generatedViewModel.Contains("private void RememberMeCheckBox(string? commandParameter)", StringComparison.Ordinal),
                "The generated ViewModel did not include the parameterized CheckBox command.");
            Check(generatedViewModel.Contains("private void PinnedToggleButton(string? commandParameter)", StringComparison.Ordinal),
                "The generated ViewModel did not include the parameterized ToggleButton command.");
            Check(generatedViewModel.Contains("private void More(string? commandParameter)", StringComparison.Ordinal),
                "The generated ViewModel did not include the parameterized RepeatButton command.");
            Check(workbench.Editor.Text == generatedMarkup, "Apply did not synchronize the open AXAML document.");
            Check(!workbench.WorkspaceFileChangeService.CanRedo, "The applied proposal unexpectedly has redo history.");

            Check(workbench.WorkspaceFileChangeService.Undo(), "The generated files could not be undone.");
            Check(await File.ReadAllTextAsync(axamlPath) == originalMarkup, "Undo did not restore the original AXAML.");
            Check(!File.Exists(generatedViewModelPath), "Undo did not remove the newly generated ViewModel.");
            Check(workbench.Editor.Text == originalMarkup, "Undo did not synchronize the open AXAML document.");
            Check(workbench.WorkspaceFileChangeService.Redo(), "The generated files could not be redone.");
            Check(await File.ReadAllTextAsync(axamlPath) == generatedMarkup, "Redo did not restore the approved AXAML.");
            Check(await File.ReadAllTextAsync(generatedViewModelPath) == generatedViewModel,
                "Redo did not restore the generated ViewModel.");
            Check(workbench.Editor.Text == generatedMarkup, "Redo did not synchronize the open AXAML document.");

            await BuildFixtureAsync(projectPath);
            CSharpSyntaxDiagnosticService semanticService =
                (SmokeApplication.Services ?? throw new InvalidOperationException("Smoke services are unavailable."))
                .GetRequiredService<CSharpSyntaxDiagnosticService>();
            var safeContext = await semanticService.AnalyzeAxamlMvvmAsync(
                generatedMarkup, axamlPath, workbench.Workspace!, allowExistingRuntimeDataContext: true);
            Check(safeContext.IsSuccessful && safeContext.HasRuntimeDataContext,
                "The generated root DataContext was not resolved for visual review.");
            var freshGeneration = await semanticService.AnalyzeAxamlMvvmAsync(
                generatedMarkup, axamlPath, workbench.Workspace!);
            Check(!freshGeneration.IsSuccessful, "Fresh generation accepted an existing root DataContext.");
            XDocument mismatchedContext = XDocument.Parse(generatedMarkup);
            XElement root = mismatchedContext.Root!;
            XElement value = root.Element(root.Name.Namespace + "Window.DataContext")!.Elements().Single();
            value.Name = value.Name.Namespace + "OtherViewModel";
            var unsafeContext = await semanticService.AnalyzeAxamlMvvmAsync(
                mismatchedContext.ToString(), axamlPath, workbench.Workspace!, allowExistingRuntimeDataContext: true);
            Check(!unsafeContext.IsSuccessful, "Semantic analysis accepted a mismatched root DataContext.");

            await VerifyUnsavedViewModelContextAsync(workbench, semanticService, axamlPath, generatedViewModelPath);
            await VerifyMissingBindingOverlayAsync(workbench, desktop, semanticService, projectPath, axamlPath, generatedViewModelPath);

            string visualMarkup = generatedMarkup
                .Replace("{Binding UserName,", "{CompiledBinding UserName,", StringComparison.Ordinal)
                .Replace("{Binding SubmitCommand}", "{ReflectionBinding SubmitCommand}", StringComparison.Ordinal);
            Check(visualMarkup != generatedMarkup, "Could not prepare visual binding kinds.");
            workbench.Editor.Text = visualMarkup;
            await workbench.Editor.SaveCommand.ExecuteAsync(null);
            await WaitUntilAsync(
                () => workbench.AxamlDesigner.PreviewRoot?.Children.Any(node =>
                    node.StableName == "UserNameTextBox"
                    && node.Properties.TryGetValue("Text", out string? text)
                    && text.Contains("{CompiledBinding", StringComparison.Ordinal)) == true,
                "generated view visual bindings");
            await VerifyVisualBindingAsync(workbench, desktop, axamlPath, generatedViewModelPath,
                "UserNameTextBox", "Text", "CompiledBinding", "VisualName");
            await VerifyVisualBindingAsync(workbench, desktop, axamlPath, generatedViewModelPath,
                "SubmitButton", "Command", "ReflectionBinding", "VisualCommand");
            generatedMarkup = await File.ReadAllTextAsync(axamlPath);
            generatedViewModel = await File.ReadAllTextAsync(generatedViewModelPath);
            await BuildFixtureAsync(projectPath);

            string incrementalAxamlPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "ExistingView.axaml");
            string incrementalViewModelPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "ExistingViewModel.cs");
            string originalIncrementalViewModel = await File.ReadAllTextAsync(incrementalViewModelPath);
            await workbench.EditorWorkspace.OpenOrActivateAsync(incrementalAxamlPath);
            string incrementalMarkup = workbench.Editor.Text.Replace(
                "<StackPanel />",
                "<StackPanel><TextBox Text=\"{CompiledBinding ExtraName}\" />"
                + "<Button Command=\"{ReflectionBinding ExtraCommand}\" /></StackPanel>",
                StringComparison.Ordinal);
            Check(incrementalMarkup != workbench.Editor.Text, "Could not extend the controlled AXAML fixture.");
            workbench.Editor.Text = incrementalMarkup;
            await workbench.Editor.SaveCommand.ExecuteAsync(null);
            string sentinelPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "Unrelated.txt");
            await File.WriteAllTextAsync(sentinelPath, "unchanged");
            string originalCodeBehind = await File.ReadAllTextAsync(Path.ChangeExtension(incrementalAxamlPath, ".axaml.cs"));
            await WaitUntilAsync(() => workbench.GenerateAxamlMvvmCommand.CanExecute(null),
                "incremental MVVM generation becoming available");
            generating = workbench.GenerateAxamlMvvmCommand.ExecuteAsync(null);
            review = await WaitForReviewAsync(desktop, generating, workbench);
            Click(review, "Cancel");
            await generating.WaitAsync(TimeSpan.FromMinutes(2));
            Check(await File.ReadAllTextAsync(incrementalViewModelPath) == originalIncrementalViewModel,
                "Cancelling incremental generation changed the ViewModel.");

            generating = workbench.GenerateAxamlMvvmCommand.ExecuteAsync(null);
            review = await WaitForReviewAsync(desktop, generating, workbench);
            Click(review, "Apply 1 change(s)");
            await generating.WaitAsync(TimeSpan.FromMinutes(2));
            string incrementalViewModel = await File.ReadAllTextAsync(incrementalViewModelPath);
            Check(incrementalViewModel.Contains("ExtraName", StringComparison.Ordinal)
                && incrementalViewModel.Contains("private void Extra()", StringComparison.Ordinal)
                && incrementalViewModel.Contains("// preserve", StringComparison.Ordinal),
                "Incremental generation did not add the property and command while preserving existing source.");
            Check(await File.ReadAllTextAsync(incrementalAxamlPath) == incrementalMarkup
                && workbench.Editor.Text == incrementalMarkup
                && await File.ReadAllTextAsync(sentinelPath) == "unchanged"
                && await File.ReadAllTextAsync(Path.ChangeExtension(incrementalAxamlPath, ".axaml.cs")) == originalCodeBehind
                && await File.ReadAllTextAsync(axamlPath) == generatedMarkup
                && await File.ReadAllTextAsync(generatedViewModelPath) == generatedViewModel,
                "Incremental generation changed AXAML or unrelated files.");
            Check(workbench.WorkspaceFileChangeService.Undo()
                && await File.ReadAllTextAsync(incrementalViewModelPath) == originalIncrementalViewModel,
                "Incremental generation could not be undone.");
            Check(workbench.WorkspaceFileChangeService.Redo()
                && await File.ReadAllTextAsync(incrementalViewModelPath) == incrementalViewModel,
                "Incremental generation could not be redone.");
            await BuildFixtureAsync(projectPath);
            await VerifyReferencedViewModelContextAsync(workbench, semanticService);
            Console.WriteLine("Workbench MVVM: generation and visual binding review, source preservation, undo/redo and generated-project build verified.");
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            exitCode = 1;
        }

        desktop.Shutdown(exitCode);
    }

    private static async Task VerifyBindingImportsAsync(
        MainWindowViewModel workbench,
        IClassicDesktopStyleApplicationLifetime desktop,
        CSharpSyntaxDiagnosticService semanticService)
    {
        string root = Path.Combine(s_root, "ImportFixture");
        Directory.CreateDirectory(root);
        File.Copy(Path.Combine(s_root, "Fixture", "Directory.Build.props"), Path.Combine(root, "Directory.Build.props"));
        string projectPath = Path.Combine(root, "ImportFixture.csproj");
        string importPath = Path.Combine(root, "Binding.props");
        string sourcePath = Path.Combine(root, "ViewModel.cs");
        string axamlPath = Path.Combine(root, "View.axaml");
        const string inactive = "<Project><PropertyGroup><DefineConstants>$(DefineConstants)</DefineConstants></PropertyGroup></Project>";
        const string active = "<Project><PropertyGroup><DefineConstants>$(DefineConstants);EXTERNAL_MEMBER</DefineConstants></PropertyGroup></Project>";
        const string source = """
            using CommunityToolkit.Mvvm.ComponentModel;
            namespace Sample;
            public partial class ViewModel : ObservableObject
            {
            #if EXTERNAL_MEMBER
                public string ImportMember { get; set; } = "";
            #endif
            }
            """;
        const string markup = """
            <Window xmlns="https://github.com/avaloniaui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:vm="using:Sample" x:Class="Sample.View" x:DataType="vm:ViewModel">
              <Window.DataContext><vm:ViewModel /></Window.DataContext>
              <TextBox x:Name="Box" Text="saved" />
            </Window>
            """;
        File.WriteAllText(projectPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup>
              <Import Project="Binding.props" />
              <ItemGroup><PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(importPath, inactive);
        File.WriteAllText(sourcePath, source);
        File.WriteAllText(Path.Combine(root, "View.axaml.cs"), "namespace Sample; public partial class View { }");
        File.WriteAllText(axamlPath, markup);
        await BuildFixtureAsync(projectPath);
        await VerifySnapshotDispatcherAsync(projectPath);
        await workbench.OpenWorkspaceFileAsync(projectPath);
        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
        var designer = workbench.AxamlDesigner;
        designer.SelectedNode = designer.PreviewRoot!.StableName == "Box"
            ? designer.PreviewRoot
            : designer.PreviewRoot.Children.Single(node => node.StableName == "Box");
        designer.SetBindingContext([]);
        var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        MethodInfo capture = typeof(CSharpSyntaxDiagnosticService).GetMethod(
            "CaptureBindingSemanticDiskSnapshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)capture.Invoke(semanticService, [projectPath, new Dictionary<string, string>(), CancellationToken.None])!;
        PropertyInfo evaluationHook = typeof(CSharpSyntaxDiagnosticService).GetProperty(
            "BeforeBindingSnapshotEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        using ManualResetEventSlim evaluationStarted = new();
        using ManualResetEventSlim releaseEvaluation = new();
        using ManualResetEventSlim dispatcherRan = new();
        int hookCount = 0;
        bool evaluationOnDispatcher = false;
        bool pumpedBeforeRelease = false;
        evaluationHook.SetValue(semanticService, (Action)(() =>
        {
            if (Interlocked.Increment(ref hookCount) == 1)
            {
                evaluationOnDispatcher = Dispatcher.UIThread.CheckAccess();
                evaluationStarted.Set();
                if (!releaseEvaluation.Wait(TimeSpan.FromMinutes(2)))
                {
                    throw new TimeoutException("The binding evaluation gate was not released.");
                }
            }
        }));
        row.NewMemberName = "BeforeContextChange";
        Task probe = Task.Run(() =>
        {
            if (!evaluationStarted.Wait(TimeSpan.FromMinutes(2)))
            {
                throw new TimeoutException("The binding evaluation gate was not reached.");
            }
            Dispatcher.UIThread.Post(() =>
            {
                row.NewMemberName = "AfterContextChange";
                dispatcherRan.Set();
            });
            pumpedBeforeRelease = dispatcherRan.Wait(TimeSpan.FromSeconds(5));
            releaseEvaluation.Set();
        });
        try
        {
            Task gated = designer.ApplyBindingRowAsync(row);
            await probe.WaitAsync(TimeSpan.FromMinutes(2));
            await gated.WaitAsync(TimeSpan.FromMinutes(2));
            Check(pumpedBeforeRelease && !evaluationOnDispatcher,
                "The UI dispatcher was blocked by binding snapshot evaluation.");
            Check(!desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any()
                && await File.ReadAllTextAsync(sourcePath) == source
                && await File.ReadAllTextAsync(axamlPath) == markup,
                "A binding context edit during snapshot evaluation reached review or changed files.");
            Console.WriteLine("Binding snapshot: dispatcher pumped and a changed binding request was rejected.");
        }
        finally
        {
            releaseEvaluation.Set();
            evaluationHook.SetValue(semanticService, null);
        }
        designer.SetBindingContext([]);
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        row.NewMemberName = "ImportMember";
        Task pending = designer.ApplyBindingRowAsync(row);
        WorkspaceFileChangeReviewDialog review = await WaitForReviewAsync(desktop, pending, workbench);
        await File.WriteAllTextAsync(importPath, active);
        Click(review, "Apply 2 change(s)");
        bool blocked = !pending.IsCompleted && desktop.Windows.Contains(review);
        if (blocked)
        {
            Click(review, "Cancel");
        }
        await pending.WaitAsync(TimeSpan.FromMinutes(2));
        bool applied = (await File.ReadAllTextAsync(sourcePath)).Contains("partial string ImportMember", StringComparison.Ordinal);
        if (!blocked)
        {
            Check(workbench.WorkspaceFileChangeService.Undo(), "Could not undo import reproduction.");
        }
        Check(blocked && !applied && await File.ReadAllTextAsync(sourcePath) == source
            && await File.ReadAllTextAsync(axamlPath) == markup,
            $"Changed DefineConstants import was accepted after semantic analysis: blocked={blocked}, generated={applied}.");

        await semanticService.RefreshProjectContextAsync(projectPath);
        AxamlMvvmSemanticResolution activeResolution = await semanticService.AnalyzeAxamlMvvmAsync(
            markup, axamlPath, workbench.Workspace!, CancellationToken.None, allowExistingRuntimeDataContext: true);
        Check(activeResolution.IsSuccessful && activeResolution.ViewModelMembers.Any(member => member.Name == "ImportMember"),
            "The changed imported constant did not expose the conditional member.");
        await File.WriteAllTextAsync(importPath, inactive);
        await semanticService.RefreshProjectContextAsync(projectPath);
        designer.SetBindingContext([]);
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        row.NewMemberName = "ImportMember";
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyInfo gate = typeof(MainWindowViewModel).GetProperty(
            "BindingApplyResultAwaiter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        gate.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, Task<AxamlMvvmSemanticResolution>>)(async result =>
        {
            Check(result.IsSuccessful && result.ViewModelMembers.All(member => member.Name != "ImportMember"),
                "The gated semantic result did not use the inactive import.");
            started.TrySetResult();
            await release.Task;
            return result;
        }));
        try
        {
            pending = designer.ApplyBindingRowAsync(row);
            await started.Task.WaitAsync(TimeSpan.FromMinutes(2));
            await File.WriteAllTextAsync(importPath, active);
            release.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromMinutes(2));
            Check(!desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any()
                && await File.ReadAllTextAsync(sourcePath) == source
                && await File.ReadAllTextAsync(axamlPath) == markup,
                "A post-analysis import edit reached review or changed files.");
        }
        finally
        {
            release.TrySetResult();
            gate.SetValue(workbench, null);
            await File.WriteAllTextAsync(importPath, inactive);
        }

        designer.SetBindingContext([]);
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        row.NewMemberName = "FreshMember";
        pending = designer.ApplyBindingRowAsync(row);
        review = await WaitForReviewAsync(desktop, pending, workbench);
        Click(review, "Apply 2 change(s)");
        await pending.WaitAsync(TimeSpan.FromMinutes(2));
        Check((await File.ReadAllTextAsync(sourcePath)).Contains("FreshMember", StringComparison.Ordinal)
            && workbench.WorkspaceFileChangeService.Undo()
            && await File.ReadAllTextAsync(sourcePath) == source
            && await File.ReadAllTextAsync(axamlPath) == markup
            && workbench.WorkspaceFileChangeService.Redo(),
            "An unchanged import did not permit normal apply and undo/redo.");
        Console.WriteLine("Binding imports: changed constants rejected after semantic result and during review; fresh apply and undo/redo verified.");
    }

    private static async Task VerifySnapshotDispatcherAsync(string projectPath)
    {
        using CSharpSyntaxDiagnosticService service = new();
        MethodInfo capture = typeof(CSharpSyntaxDiagnosticService).GetMethod(
            "CaptureBindingSemanticDiskSnapshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo hook = typeof(CSharpSyntaxDiagnosticService).GetProperty(
            "BeforeBindingSnapshotEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Dictionary<string, string> overlays = new();
        Task Capture(CancellationToken token) => (Task)capture.Invoke(service, [projectPath, overlays, token])!;
        await Capture(CancellationToken.None);
        using ManualResetEventSlim started = new();
        using ManualResetEventSlim release = new();
        using ManualResetEventSlim dispatched = new();
        bool onDispatcher = false;
        bool pumped = false;
        hook.SetValue(service, (Action)(() =>
        {
            onDispatcher = Dispatcher.UIThread.CheckAccess();
            started.Set();
            if (!release.Wait(TimeSpan.FromMinutes(2)))
            {
                throw new TimeoutException("The snapshot hash gate was not released.");
            }
        }));
        Task probe = Task.Run(() =>
        {
            if (!started.Wait(TimeSpan.FromMinutes(2)))
            {
                throw new TimeoutException("The snapshot hash gate was not reached.");
            }
            Dispatcher.UIThread.Post(dispatched.Set);
            pumped = dispatched.Wait(TimeSpan.FromSeconds(5));
            release.Set();
        });
        try
        {
            Task pending = Capture(CancellationToken.None);
            await probe.WaitAsync(TimeSpan.FromMinutes(2));
            await pending.WaitAsync(TimeSpan.FromMinutes(2));
            Check(pumped && !onDispatcher, "The UI dispatcher was blocked by the initial snapshot hash.");
            Console.WriteLine("Snapshot hash: dispatcher pumped while the worker was gated.");
        }
        finally
        {
            release.Set();
            hook.SetValue(service, null);
        }

        using ManualResetEventSlim activeStarted = new();
        using ManualResetEventSlim releaseActive = new();
        using CancellationTokenSource activeCancellation = new();
        using CancellationTokenSource queuedCancellation = new();
        hook.SetValue(service, (Action)(() =>
        {
            activeStarted.Set();
            if (!releaseActive.Wait(TimeSpan.FromMinutes(2)))
            {
                throw new TimeoutException("The cancellation gate was not released.");
            }
        }));
        Task active = Capture(activeCancellation.Token);
        try
        {
            Check(await Task.Run(() => activeStarted.Wait(TimeSpan.FromMinutes(2))),
                "The active snapshot did not reach the cancellation gate.");
            Task queued = Capture(queuedCancellation.Token);
            queuedCancellation.Cancel();
            await ExpectCancelledAsync(queued);
            activeCancellation.Cancel();
            releaseActive.Set();
            await ExpectCancelledAsync(active);
        }
        finally
        {
            releaseActive.Set();
            try
            {
                await active;
            }
            catch (OperationCanceledException)
            {
            }
            hook.SetValue(service, null);
        }

        hook.SetValue(service, (Action)(() => throw new IOException("Controlled snapshot failure.")));
        try
        {
            await Capture(CancellationToken.None);
            throw new InvalidOperationException("The snapshot failure was not propagated.");
        }
        catch (IOException exception) when (exception.Message == "Controlled snapshot failure.")
        {
        }
        finally
        {
            hook.SetValue(service, null);
        }

        Task captured = Capture(CancellationToken.None);
        await captured.WaitAsync(TimeSpan.FromMinutes(2));
        object snapshot = captured.GetType().GetProperty("Result")!.GetValue(captured)!;
        MethodInfo isCurrent = snapshot.GetType().GetMethod("IsCurrent", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string addedSource = Path.Combine(Path.GetDirectoryName(projectPath)!, "AddedDuringReview.cs");
        string originalProject = await File.ReadAllTextAsync(projectPath);
        try
        {
            await File.WriteAllTextAsync(addedSource, "public class AddedDuringReview { }");
            Check(!(bool)isCurrent.Invoke(snapshot, null)!, "A new Compile item was not rejected.");
            File.Delete(addedSource);
            await File.WriteAllTextAsync(projectPath, originalProject.Replace(
                "<TargetFramework>net10.0</TargetFramework>",
                "<TargetFrameworks>net9.0;net10.0</TargetFrameworks>", StringComparison.Ordinal));
            await service.RefreshProjectContextAsync(projectPath);
            try
            {
                await Capture(CancellationToken.None);
                throw new InvalidOperationException("A multi-target snapshot was accepted.");
            }
            catch (InvalidOperationException exception) when (exception.Message.Contains("multiple frameworks", StringComparison.Ordinal))
            {
            }
        }
        finally
        {
            if (File.Exists(addedSource))
            {
                File.Delete(addedSource);
            }
            await File.WriteAllTextAsync(projectPath, originalProject);
        }
        Console.WriteLine("Snapshot cancellation, failure, Compile change and multi-target rejection verified.");
    }

    private static async Task ExpectCancelledAsync(Task task)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        throw new InvalidOperationException("The snapshot operation did not observe cancellation.");
    }

    private static async Task VerifyReferencedViewModelContextAsync(
        MainWindowViewModel workbench,
        CSharpSyntaxDiagnosticService semanticService)
    {
        string root = Path.Combine(s_root, "ReferenceFixture");
        string consumer = Path.Combine(root, "Consumer");
        string library = Path.Combine(root, "Library");
        Directory.CreateDirectory(consumer);
        Directory.CreateDirectory(library);
        File.Copy(Path.Combine(s_root, "Fixture", "Directory.Build.props"), Path.Combine(root, "Directory.Build.props"));
        string projectPath = Path.Combine(consumer, "Consumer.csproj");
        string libraryPath = Path.Combine(library, "Library.csproj");
        string viewModelPath = Path.Combine(library, "ReferencedViewModel.cs");
        string axamlPath = Path.Combine(consumer, "ReferenceView.axaml");
        string projectText = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Avalonia" Version="12.1.5" />
                <ProjectReference Include="../Library/Library.csproj" />
              </ItemGroup>
            </Project>
            """;
        File.WriteAllText(projectPath, projectText);
        File.WriteAllText(libraryPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup>
            </Project>
            """);
        string savedViewModel = """
            namespace Referenced;
            public class ReferencedViewModel
            {
                public string DiskCaption { get; set; } = "";
            }
            """;
        File.WriteAllText(viewModelPath, savedViewModel);
        File.WriteAllText(Path.Combine(consumer, "ReferenceView.axaml.cs"),
            "using Avalonia.Controls; using Referenced; namespace Consumer; public partial class ReferenceView : Window { public ReferenceView() { DataContext = new ReferencedViewModel(); } }");
        string markup = """
            <Window xmlns="https://github.com/avaloniaui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Class="Consumer.ReferenceView">
              <StackPanel><TextBox x:Name="CaptionBox" Text="{Binding OverlayCaption}" /></StackPanel>
            </Window>
            """;
        File.WriteAllText(axamlPath, markup);
        byte[] markupBytes = await File.ReadAllBytesAsync(axamlPath);
        byte[] viewModelBytes = await File.ReadAllBytesAsync(viewModelPath);
        await BuildFixtureAsync(projectPath, restoreOnly: true);
        await workbench.OpenWorkspaceFileAsync(projectPath);
        await workbench.EditorWorkspace.OpenOrActivateAsync(viewModelPath);
        EditorTabViewModel viewModelTab = workbench.EditorWorkspace.ActiveTab;
        string overlay = savedViewModel.Replace("DiskCaption", "OverlayCaption", StringComparison.Ordinal);
        viewModelTab.Editor.Text = overlay;
        PropertyInfo gate = typeof(CSharpSyntaxDiagnosticService).GetProperty(
            "BeforeAxamlCompilationAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The existing AXAML compilation test hook is unavailable.");
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
        }));
        try
        {
            await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
            var designer = workbench.AxamlDesigner;
            designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
            var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
            await started.Task.WaitAsync(TimeSpan.FromMinutes(2));
            row.BindingMode = AxamlBindingMode.OneWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
            release.TrySetResult();
            await WaitUntilAsync(() => row.IsSelectingExistingMember && row.SelectedMember == "OverlayCaption",
                "referenced unsaved ViewModel context");
            Check(row.BindingMode == AxamlBindingMode.OneWay && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.LostFocus,
                "Referenced context refresh lost pending binding options.");
            gate.SetValue(semanticService, null);
            viewModelTab = await VerifyLateBindingResultsAsync(workbench, viewModelTab, overlay, axamlPath, projectPath, libraryPath);
            TaskCompletionSource abaStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource abaCanceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource abaRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource abaNewStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource abaNewRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource abaRefreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int abaCalls = 0;
            gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
            {
                if (Interlocked.Increment(ref abaCalls) == 1)
                {
                    using CancellationTokenRegistration registration = token.Register(() => abaCanceled.TrySetResult());
                    abaStarted.TrySetResult();
                    await abaRelease.Task;
                }
                else
                {
                    abaNewStarted.TrySetResult();
                    await abaNewRelease.Task.WaitAsync(token);
                }
            }));
            NotifyCollectionChangedEventHandler abaRefresh = (_, _) => abaRefreshed.TrySetResult();
            try
            {
                string stateA = overlay + "\n";
                viewModelTab.Editor.Text = stateA;
                await abaStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                viewModelTab.Editor.Text = overlay.Replace("OverlayCaption", "OtherCaption", StringComparison.Ordinal);
                viewModelTab.Editor.Text = stateA;
                await abaCanceled.Task.WaitAsync(TimeSpan.FromMinutes(2));
                abaRelease.TrySetResult();
                await abaNewStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                designer.BindingRows.CollectionChanged += abaRefresh;
                abaNewRelease.TrySetResult();
                await abaRefreshed.Task.WaitAsync(TimeSpan.FromMinutes(2));
                Check(row.IsSelectingExistingMember && row.SelectedMember == "OverlayCaption"
                    && row.BindingMode == AxamlBindingMode.OneWay
                    && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.LostFocus,
                    "ABA refresh lost the current referenced member or pending options.");
                overlay = stateA;
            }
            finally
            {
                abaRelease.TrySetResult();
                abaNewRelease.TrySetResult();
                designer.BindingRows.CollectionChanged -= abaRefresh;
            }
            gate.SetValue(semanticService, null);
            designer.ApplyBindingRow(row);
            string applied = workbench.Editor.Text;
            Check(applied.Contains("Mode=OneWay", StringComparison.Ordinal)
                && applied.Contains("UpdateSourceTrigger=LostFocus", StringComparison.Ordinal),
                "Referenced binding options were not applied.");
            designer.UndoCommand.Execute(null);
            Check(workbench.Editor.Text == markup, "Referenced binding undo failed.");
            designer.RedoCommand.Execute(null);
            Check(workbench.Editor.Text == applied, "Referenced binding redo failed.");
            byte[] currentMarkupBytes = await File.ReadAllBytesAsync(axamlPath);
            byte[] currentViewModelBytes = await File.ReadAllBytesAsync(viewModelPath);
            Check(viewModelTab.Editor.Text == overlay
                && markupBytes.SequenceEqual(currentMarkupBytes)
                && viewModelBytes.SequenceEqual(currentViewModelBytes),
                "Referenced binding changed the editor overlay or backing files.");

            TaskCompletionSource staleStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource staleCanceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource staleRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int calls = 0;
            gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    using CancellationTokenRegistration registration = token.Register(() => staleCanceled.TrySetResult());
                    staleStarted.TrySetResult();
                    await staleRelease.Task;
                }
            }));
            try
            {
                viewModelTab.Editor.Text = overlay + "\n";
                await staleStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                Check(workbench.EditorWorkspace.TryClose(viewModelTab, discardProtected: true),
                    "Could not close the referenced editor after explicitly discarding its dirty buffer.");
                await staleCanceled.Task.WaitAsync(TimeSpan.FromMinutes(2));
                staleRelease.TrySetResult();
                await WaitUntilAsync(
                    () => designer.BindingRows.Any(binding => binding.PropertyName == "Text"
                        && binding.AvailableMembers.Contains("DiskCaption")),
                    "closed referenced editor context");
                Check(designer.BindingRows.All(binding => !binding.AvailableMembers.Contains("OverlayCaption")),
                    "Closed editor overlay remained in the binding context.");
            }
            finally
            {
                staleRelease.TrySetResult();
                gate.SetValue(semanticService, null);
            }

            await workbench.EditorWorkspace.OpenOrActivateAsync(viewModelPath);
            viewModelTab = workbench.EditorWorkspace.ActiveTab;
            viewModelTab.Editor.Text = overlay;
            await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
            await WaitUntilAsync(() => designer.BindingRows.Any(binding => binding.PropertyName == "Text"
                && binding.AvailableMembers.Contains("OverlayCaption")), "reopened referenced overlay");
            await workbench.EditorWorkspace.OpenOrActivateAsync(projectPath);
            EditorTabViewModel projectTab = workbench.EditorWorkspace.ActiveTab;
            projectTab.Editor.Text = projectText.Replace(
                "<ProjectReference Include=\"../Library/Library.csproj\" />", "", StringComparison.Ordinal);
            await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
            row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
            row.BindingMode = AxamlBindingMode.TwoWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.PropertyChanged;
            TaskCompletionSource draftStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource draftRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource draftRefreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
            {
                draftStarted.TrySetResult();
                await draftRelease.Task.WaitAsync(token);
            }));
            NotifyCollectionChangedEventHandler draftRefresh = (_, _) => draftRefreshed.TrySetResult();
            try
            {
                viewModelTab.Editor.Text = overlay + "\n";
                await draftStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                designer.BindingRows.CollectionChanged += draftRefresh;
                draftRelease.TrySetResult();
                await draftRefreshed.Task.WaitAsync(TimeSpan.FromMinutes(2));
                Check(designer.BindingRows.Any(binding => binding.AvailableMembers.Contains("OverlayCaption"))
                    && File.ReadAllText(projectPath).Contains("ProjectReference", StringComparison.Ordinal),
                    "An unsaved project buffer changed the saved reference context.");
            }
            finally
            {
                draftRelease.TrySetResult();
                designer.BindingRows.CollectionChanged -= draftRefresh;
                gate.SetValue(semanticService, null);
            }
            TaskCompletionSource removedStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource removedCanceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource removedRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
            {
                using CancellationTokenRegistration registration = token.Register(() => removedCanceled.TrySetResult());
                removedStarted.TrySetResult();
                await removedRelease.Task;
            }));
            try
            {
                viewModelTab.Editor.Text = overlay + "\n\n";
                await removedStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                await projectTab.SaveCommand.ExecuteAsync(null);
                Check(!File.ReadAllText(projectPath).Contains("ProjectReference", StringComparison.Ordinal),
                    "Could not remove the fixture project reference.");
                await removedCanceled.Task.WaitAsync(TimeSpan.FromMinutes(2));
                gate.SetValue(semanticService, null);
                removedRelease.TrySetResult();
                await WaitUntilAsync(() => designer.BindingRows.Any(binding => binding.PropertyName == "Text")
                    && designer.BindingRows.All(binding => !binding.AvailableMembers.Contains("DiskCaption")
                        && !binding.AvailableMembers.Contains("OverlayCaption")), "removed reference context");
            }
            finally
            {
                removedRelease.TrySetResult();
                gate.SetValue(semanticService, null);
            }
            overlay += "\n\n";
            projectTab.Editor.Text = projectText;
            await projectTab.SaveCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => designer.BindingRows.Any(binding => binding.PropertyName == "Text"
                && binding.AvailableMembers.Contains("OverlayCaption")), "added reference context");
            row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
            Check(row.BindingMode == AxamlBindingMode.TwoWay
                && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.PropertyChanged,
                "Reference refresh lost pending binding options.");
            projectTab.Editor.Text = projectText.Replace(
                "<ProjectReference Include=\"../Library/Library.csproj\" />",
                "<ProjectReference Include=\"../Library/Library.csproj\" Condition=\"'false' == 'true'\" />",
                StringComparison.Ordinal);
            await projectTab.SaveCommand.ExecuteAsync(null);
            await WaitUntilAsync(() => designer.BindingRows.Any(binding => binding.PropertyName == "Text")
                && designer.BindingRows.All(binding => !binding.AvailableMembers.Contains("OverlayCaption")),
                "changed reference condition context");
            currentMarkupBytes = await File.ReadAllBytesAsync(axamlPath);
            currentViewModelBytes = await File.ReadAllBytesAsync(viewModelPath);
            Check(viewModelTab.Editor.Text == overlay
                && markupBytes.SequenceEqual(currentMarkupBytes)
                && viewModelBytes.SequenceEqual(currentViewModelBytes),
                "Removing the reference changed the reopened overlay or backing files.");
            await VerifyExternalReferenceRefreshAsync(
                workbench, semanticService, projectPath, libraryPath, projectText, projectTab,
                viewModelTab, overlay, axamlPath, markupBytes, viewModelBytes);
            Console.WriteLine("Referenced ViewModel overlay, cancellation, unsaved project buffer and saved reference removal/addition/condition verified.");
        }
        finally
        {
            release.TrySetResult();
            gate.SetValue(semanticService, null);
        }
    }

    private static async Task VerifyExternalReferenceRefreshAsync(
        MainWindowViewModel workbench,
        CSharpSyntaxDiagnosticService semanticService,
        string projectPath,
        string libraryPath,
        string projectText,
        EditorTabViewModel projectTab,
        EditorTabViewModel viewModelTab,
        string overlay,
        string axamlPath,
        byte[] markupBytes,
        byte[] viewModelBytes)
    {
        PropertyInfo awaiterProperty = typeof(MainWindowViewModel).GetProperty(
            "BindingContextResultAwaiter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo startedProperty = typeof(MainWindowViewModel).GetProperty(
            "BindingContextRefreshStarted", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task? latest = null;
        startedProperty.SetValue(workbench, (Action<Task>)(task => latest = task));
        projectTab.Editor.Text += "\n<!-- unsaved project draft -->";
        string editorProjectText = projectTab.Editor.Text;
        string reference = "<ProjectReference Include=\"../Library/Library.csproj\" />";
        string removed = projectText.Replace(reference, "", StringComparison.Ordinal);
        string conditional = projectText.Replace(reference,
            "<ProjectReference Include=\"../Library/Library.csproj\" Condition=\"'false' == 'true'\" />",
            StringComparison.Ordinal);
        var designer = workbench.AxamlDesigner;
        var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        async Task RefreshAsync()
        {
            latest = null;
            await workbench.RefreshSavedProjectBindingContextCommand.ExecuteAsync(null);
            await (latest ?? throw new InvalidOperationException("Explicit refresh did not queue the designer."))
                .WaitAsync(TimeSpan.FromMinutes(2));
        }

        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? oldRefresh = null;
        try
        {
            await File.WriteAllTextAsync(projectPath, projectText);
            await RefreshAsync();
            Check(row.AvailableMembers.Contains("OverlayCaption"), "External reference addition was not refreshed.");
            row.BindingMode = AxamlBindingMode.TwoWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.PropertyChanged;
            int calls = 0;
            awaiterProperty.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, CancellationToken, Task<AxamlMvvmSemanticResolution>>)(async (result, token) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    Check(result.ViewModelMembers.Any(member => member.Name == "OverlayCaption"),
                        "The old external-reference result was not computed.");
                    held.TrySetResult();
                    await release.Task;
                }
                return result;
            }));
            viewModelTab.Editor.Text = overlay + "\n";
            oldRefresh = latest ?? throw new InvalidOperationException("The old analysis was not queued.");
            await held.Task.WaitAsync(TimeSpan.FromMinutes(2));
            await File.WriteAllTextAsync(projectPath, removed);
            viewModelTab.Editor.Text = overlay + "\n\n";
            await (latest ?? throw new InvalidOperationException("The ordinary analysis was not queued."))
                .WaitAsync(TimeSpan.FromMinutes(2));
            Check(row.AvailableMembers.Contains("OverlayCaption"),
                "The external edit unexpectedly replaced the cached context without an explicit refresh.");
            await RefreshAsync();
            Check(!row.AvailableMembers.Contains("OverlayCaption"), "External removal was not refreshed.");
            int publications = 0;
            NotifyCollectionChangedEventHandler changed = (_, _) => publications++;
            designer.BindingRows.CollectionChanged += changed;
            try
            {
                release.TrySetResult();
                await oldRefresh.WaitAsync(TimeSpan.FromMinutes(2));
            }
            finally
            {
                designer.BindingRows.CollectionChanged -= changed;
            }
            Check(publications == 0 && !row.AvailableMembers.Contains("OverlayCaption"),
                "The old reference result overwrote the new context.");
            awaiterProperty.SetValue(workbench, null);
            await File.WriteAllTextAsync(projectPath, projectText);
            await RefreshAsync();
            Check(row.AvailableMembers.Contains("OverlayCaption"), "External reference re-addition was not refreshed.");
            await File.WriteAllTextAsync(projectPath, conditional);
            await RefreshAsync();
            Check(!row.AvailableMembers.Contains("OverlayCaption"), "External reference condition was not refreshed.");
            await File.WriteAllTextAsync(projectPath, projectText);
            await RefreshAsync();
            Check(row.AvailableMembers.Contains("OverlayCaption")
                && row.BindingMode == AxamlBindingMode.TwoWay
                && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.PropertyChanged,
                "External refresh lost the unsaved source or pending binding options.");
            string beforeApply = workbench.Editor.Text;
            designer.ApplyBindingRow(row);
            string applied = workbench.Editor.Text;
            designer.UndoCommand.Execute(null);
            Check(workbench.Editor.Text == beforeApply, "Designer undo failed after external refresh.");
            designer.RedoCommand.Execute(null);
            Check(applied != beforeApply && applied.Contains("Mode=TwoWay", StringComparison.Ordinal)
                && applied.Contains("UpdateSourceTrigger=PropertyChanged", StringComparison.Ordinal)
                && workbench.Editor.Text == applied, "Designer redo failed after external refresh.");
            byte[] currentMarkup = await File.ReadAllBytesAsync(axamlPath);
            byte[] currentViewModel = await File.ReadAllBytesAsync(viewModelTab.FilePath!);
            Check(projectTab.Editor.Text == editorProjectText && viewModelTab.Editor.Text == overlay + "\n\n"
                && markupBytes.SequenceEqual(currentMarkup)
                && viewModelBytes.SequenceEqual(currentViewModel),
                "External refresh overwrote an editor buffer or backing file.");

            SemaphoreSlim serviceGate = (SemaphoreSlim)typeof(CSharpSyntaxDiagnosticService)
                .GetField("_workspaceGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(semanticService)!;
            await serviceGate.WaitAsync();
            Task refresh;
            try
            {
                refresh = workbench.RefreshSavedProjectBindingContextCommand.ExecuteAsync(null);
                await workbench.OpenWorkspaceFileAsync(libraryPath);
                latest = null;
            }
            finally
            {
                serviceGate.Release();
            }
            await refresh.WaitAsync(TimeSpan.FromMinutes(2));
            Check(latest is null, "A refresh from the previous workspace queued a designer analysis in the new workspace.");
            await workbench.OpenWorkspaceFileAsync(projectPath);
            await RefreshAsync();
            Check(row.AvailableMembers.Contains("OverlayCaption"), "Refresh after workspace switch did not use the current workspace.");
            Console.WriteLine("External ProjectReference edits and explicit Workbench refresh, stale result, buffers, options, undo/redo and workspace switch verified.");
        }
        finally
        {
            release.TrySetResult();
            awaiterProperty.SetValue(workbench, null);
            startedProperty.SetValue(workbench, null);
            if (oldRefresh is not null)
            {
                await oldRefresh.WaitAsync(TimeSpan.FromMinutes(2));
            }
        }
    }
    private static async Task<EditorTabViewModel> VerifyLateBindingResultsAsync(
        MainWindowViewModel workbench,
        EditorTabViewModel viewModelTab,
        string overlay,
        string axamlPath,
        string projectPath,
        string libraryPath)
    {
        PropertyInfo awaiterProperty = typeof(MainWindowViewModel).GetProperty(
            "BindingContextResultAwaiter", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The result handoff hook is unavailable.");
        PropertyInfo startedProperty = typeof(MainWindowViewModel).GetProperty(
            "BindingContextRefreshStarted", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The refresh observation hook is unavailable.");
        var designer = workbench.AxamlDesigner;
        var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        string otherAxamlPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "OtherReferenceView.axaml");
        File.WriteAllText(otherAxamlPath, File.ReadAllText(axamlPath));
        string originalSourcePath = viewModelTab.FilePath!;
        string otherSourcePath = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(axamlPath)!)!, "OtherSource.cs");
        File.WriteAllText(otherSourcePath, "// unrelated source\n");
        Task? latestRefresh = null;
        startedProperty.SetValue(workbench, (Action<Task>)(task => latestRefresh = task));
        try
        {
            foreach (string scenario in new[] { "replacement", "aba", "exception", "tab-aba", "path-aba", "workspace-aba", "source-path" })
            {
                TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
                TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
                int calls = 0;
                CancellationToken oldToken = default;
                awaiterProperty.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, CancellationToken, Task<AxamlMvvmSemanticResolution>>)(async (result, token) =>
                {
                    if (Interlocked.Increment(ref calls) == 1)
                    {
                        oldToken = token;
                        Check(result.IsSuccessful && result.ViewModelMembers.Any(member => member.Name == "OverlayCaption"),
                            "The held result was not the computed A context.");
                        held.TrySetResult();
                        await release.Task;
                        if (scenario == "exception")
                        {
                            throw new InvalidOperationException("late synthetic failure");
                        }
                    }

                    return result;
                }));
                Task? oldRefresh = null;
                EditorTabViewModel? otherSourceTab = null;
                try
                {
                    viewModelTab.Editor.Text = overlay + "\n";
                    oldRefresh = latestRefresh ?? throw new InvalidOperationException("A refresh was not queued.");
                    await held.Task.WaitAsync(TimeSpan.FromMinutes(2));
                    if (scenario == "tab-aba")
                    {
                        await workbench.EditorWorkspace.OpenOrActivateAsync(viewModelTab.FilePath!);
                        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
                        designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
                        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
                    }
                    else if (scenario == "path-aba")
                    {
                        await workbench.EditorWorkspace.OpenOrActivateAsync(otherAxamlPath);
                        var otherDesigner = workbench.AxamlDesigner;
                        otherDesigner.SelectedNode = otherDesigner.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
                        await (latestRefresh ?? throw new InvalidOperationException("The other path refresh was not queued."))
                            .WaitAsync(TimeSpan.FromMinutes(2));
                        Check(otherDesigner.BindingRows.Any(binding => binding.AvailableMembers.Contains("OverlayCaption")),
                            "The other AXAML path context was not published.");
                        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
                        designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
                        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
                    }
                    else if (scenario == "workspace-aba")
                    {
                        CSharpWorkspace originalWorkspace = workbench.Workspace!;
                        await workbench.OpenWorkspaceFileAsync(libraryPath);
                        Check(!ReferenceEquals(originalWorkspace, workbench.Workspace), "The workspace did not change.");
                        await (latestRefresh ?? throw new InvalidOperationException("The other workspace refresh was not queued."))
                            .WaitAsync(TimeSpan.FromMinutes(2));
                        await workbench.OpenWorkspaceFileAsync(projectPath);
                    }
                    else if (scenario == "source-path")
                    {
                        Check(workbench.EditorWorkspace.TryClose(viewModelTab, discardProtected: true),
                            "Could not discard and close the fixture source tab.");
                        await workbench.EditorWorkspace.OpenOrActivateAsync(otherSourcePath);
                        otherSourceTab = workbench.EditorWorkspace.ActiveTab;
                        otherSourceTab.Editor.Text = overlay + "\n";
                        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
                        designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
                        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
                    }
                    else
                    {
                        viewModelTab.Editor.Text = overlay.Replace("OverlayCaption", "OtherCaption", StringComparison.Ordinal);
                        if (scenario == "aba")
                        {
                            await (latestRefresh ?? throw new InvalidOperationException("The intermediate refresh was not queued."))
                                .WaitAsync(TimeSpan.FromMinutes(2));
                            Check(row.AvailableMembers.Contains("OtherCaption"), "The intermediate ABA context was not published.");
                            viewModelTab.Editor.Text = overlay + "\n";
                        }
                    }
                    Check(oldToken.IsCancellationRequested, $"The held {scenario} analysis was not cancelled.");
                    row.BindingMode = AxamlBindingMode.TwoWay;
                    row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.PropertyChanged;
                    Task newRefresh = latestRefresh ?? throw new InvalidOperationException("B refresh was not queued.");
                    Check(!ReferenceEquals(oldRefresh, newRefresh), "The newer refresh was not started.");
                    await newRefresh.WaitAsync(TimeSpan.FromMinutes(2));
                    string expected = scenario == "source-path" ? "DiskCaption"
                        : scenario is "aba" or "tab-aba" or "path-aba" or "workspace-aba" ? "OverlayCaption" : "OtherCaption";
                    Check(row.AvailableMembers.Contains(expected), $"The newer {scenario} context was not published.");
                    int publications = 0;
                    NotifyCollectionChangedEventHandler changed = (_, _) => publications++;
                    designer.BindingRows.CollectionChanged += changed;
                    try
                    {
                        release.TrySetResult();
                        await oldRefresh.WaitAsync(TimeSpan.FromMinutes(2));
                    }
                    finally
                    {
                        designer.BindingRows.CollectionChanged -= changed;
                    }
                    Check(publications == 0 && row.AvailableMembers.Contains(expected)
                        && row.BindingMode == AxamlBindingMode.TwoWay
                        && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.PropertyChanged,
                        $"The late {scenario} result or exception replaced the newer context or draft.");
                }
                finally
                {
                    release.TrySetResult();
                    awaiterProperty.SetValue(workbench, null);
                    if (oldRefresh is not null)
                    {
                        await oldRefresh.WaitAsync(TimeSpan.FromMinutes(2));
                    }
                }
                if (otherSourceTab is not null)
                {
                    Check(workbench.EditorWorkspace.TryClose(otherSourceTab, discardProtected: true),
                        "Could not discard the alternate fixture source tab.");
                    await workbench.EditorWorkspace.OpenOrActivateAsync(originalSourcePath);
                    viewModelTab = workbench.EditorWorkspace.ActiveTab;
                    viewModelTab.Editor.Text = overlay;
                    await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
                    designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "CaptionBox");
                    row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
                }
                viewModelTab.Editor.Text = overlay;
                await (latestRefresh ?? throw new InvalidOperationException("The restored refresh was not queued."))
                    .WaitAsync(TimeSpan.FromMinutes(2));
                await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayCaption"), "restored late-result context");
            }
            row.BindingMode = AxamlBindingMode.OneWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
        }
        finally
        {
            awaiterProperty.SetValue(workbench, null);
            startedProperty.SetValue(workbench, null);
        }
        Console.WriteLine("Post-computation Workbench result handoff: replacement, ABA, tab/path/workspace ABA, source path, cancellation and stale exception verified.");
        return viewModelTab;
    }

    private static async Task VerifyUnsavedViewModelContextAsync(
        MainWindowViewModel workbench,
        CSharpSyntaxDiagnosticService semanticService,
        string axamlPath,
        string viewModelPath)
    {
        byte[] markupBytes = await File.ReadAllBytesAsync(axamlPath);
        byte[] viewModelBytes = await File.ReadAllBytesAsync(viewModelPath);
        string savedMarkup = await File.ReadAllTextAsync(axamlPath);
        string savedViewModel = await File.ReadAllTextAsync(viewModelPath);
        await workbench.EditorWorkspace.OpenOrActivateAsync(viewModelPath);
        EditorTabViewModel viewModelTab = workbench.EditorWorkspace.ActiveTab;
        int closingBrace = savedViewModel.LastIndexOf('}');
        Check(closingBrace >= 0, "The fixture ViewModel has no class body.");
        viewModelTab.Editor.Text = savedViewModel.Insert(
            closingBrace, "\n    public string OverlayCaption { get; set; } = \"\";\n");
        Check(viewModelTab.Editor.Text != savedViewModel, "The ViewModel overlay was not edited.");

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyInfo gate = typeof(CSharpSyntaxDiagnosticService).GetProperty(
            "BeforeAxamlCompilationAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The existing AXAML compilation test hook is unavailable.");
        gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async token =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
        }));
        try
        {
            await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
            string draftMarkup = savedMarkup.Replace(
                "{Binding UserName,", "{Binding OverlayCaption,", StringComparison.Ordinal);
            Check(draftMarkup != savedMarkup, "The fixture binding was not found.");
            workbench.Editor.Text = draftMarkup;
            var designer = workbench.AxamlDesigner;
            designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "UserNameTextBox");
            var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
            await started.Task.WaitAsync(TimeSpan.FromMinutes(2));
            row.BindingMode = AxamlBindingMode.OneWay;
            row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
            TaskCompletionSource refreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            NotifyCollectionChangedEventHandler onRefresh = (_, _) => refreshed.TrySetResult();
            designer.BindingRows.CollectionChanged += onRefresh;
            try
            {
                release.TrySetResult();
                await refreshed.Task.WaitAsync(TimeSpan.FromMinutes(2));
            }
            finally
            {
                designer.BindingRows.CollectionChanged -= onRefresh;
            }
            Check(row.IsSelectingExistingMember && row.SelectedMember == "OverlayCaption"
                && row.BindingMode == AxamlBindingMode.OneWay
                && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.LostFocus,
                $"Unsaved ViewModel overlay was not recognized: selected={row.SelectedMember}, new={row.NewMemberName}, mode={row.BindingMode}, trigger={row.UpdateSourceTrigger}.");

            string originalOverlay = viewModelTab.Editor.Text;
            TaskCompletionSource staleStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource releaseStale = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int calls = 0;
            gate.SetValue(semanticService, (Func<CancellationToken, Task>)(async _ =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    staleStarted.TrySetResult();
                    await releaseStale.Task;
                }
            }));
            try
            {
                viewModelTab.Editor.Text = originalOverlay + "\n";
                await staleStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                viewModelTab.Editor.Text = originalOverlay.Replace("OverlayCaption", "ReplacementCaption", StringComparison.Ordinal);
                releaseStale.TrySetResult();
                await WaitUntilAsync(() => row.AvailableMembers.Contains("ReplacementCaption"), "newer ViewModel overlay");
                Check(!row.AvailableMembers.Contains("OverlayCaption")
                    && row.BindingMode == AxamlBindingMode.OneWay
                    && row.UpdateSourceTrigger == AxamlBindingUpdateSourceTrigger.LostFocus,
                    "The stale ViewModel analysis replaced the newer overlay or binding draft.");
            }
            finally
            {
                releaseStale.TrySetResult();
                gate.SetValue(semanticService, null);
            }

            viewModelTab.Editor.Text = originalOverlay;
            await WaitUntilAsync(() => row.IsSelectingExistingMember && row.SelectedMember == "OverlayCaption",
                "restored ViewModel overlay");
            designer.ApplyBindingRow(row);
            Check(workbench.Editor.Text.Contains("UpdateSourceTrigger=LostFocus", StringComparison.Ordinal),
                "The pending binding options were not applied.");
            designer.UndoCommand.Execute(null);
            Check(workbench.Editor.Text == draftMarkup, "Designer undo did not restore the unsaved AXAML.");
            designer.RedoCommand.Execute(null);
            Check(workbench.Editor.Text.Contains("UpdateSourceTrigger=LostFocus", StringComparison.Ordinal),
                "Designer redo did not restore the binding edit.");
            byte[] currentMarkupBytes = await File.ReadAllBytesAsync(axamlPath);
            byte[] currentViewModelBytes = await File.ReadAllBytesAsync(viewModelPath);
            Check(viewModelTab.Editor.Text == originalOverlay
                && markupBytes.SequenceEqual(currentMarkupBytes)
                && viewModelBytes.SequenceEqual(currentViewModelBytes),
                "The overlay binding test changed the ViewModel buffer or a source file on disk.");
        }
        finally
        {
            release.TrySetResult();
            gate.SetValue(semanticService, null);
            viewModelTab.Editor.Text = savedViewModel;
            if (workbench.Editor.CurrentFilePath == axamlPath)
            {
                workbench.Editor.Text = savedMarkup;
            }
            workbench.EditorWorkspace.TryClose(viewModelTab);
        }
    }

    private static async Task VerifyStandaloneBindingAsync()
    {
        AxamlDesignerHostViewModel host = new();
        AA98_AxamlDesigner.Host.Views.MainWindow window = new() { DataContext = host };
        try
        {
            window.Show();
            host.Markup = "<TextBox xmlns='https://github.com/avaloniaui' Text='{Binding Caption}' />";
            host.Designer.SelectedNode = host.Designer.PreviewRoot;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Check(window.GetVisualDescendants().OfType<AxamlDesignerView>()
                .Any(view => ReferenceEquals(view.DataContext, host.Designer)),
                "The standalone window did not attach the shared designer.");
            var row = host.Designer.BindingRows.Single();
            row.BindingMode = AxamlBindingMode.TwoWay;
            host.Designer.SetBindingContext(
            [
                new AxamlMvvmSemanticMember("Caption", "string", IsCommand: false, IsWritable: true),
            ]);
            Check(row.IsSelectingExistingMember && row.SelectedMember == "Caption"
                && row.BindingMode == AxamlBindingMode.TwoWay,
                "The standalone binding row lost its pending mode on context refresh.");
            host.Designer.ApplyBindingRow(row);
            Check(host.Markup.Contains("Mode=TwoWay", StringComparison.Ordinal), "Standalone binding apply failed.");
            host.Designer.UndoCommand.Execute(null);
            Check(!host.Markup.Contains("Mode=TwoWay", StringComparison.Ordinal), "Standalone binding undo failed.");
            host.Designer.RedoCommand.Execute(null);
            Check(host.Markup.Contains("Mode=TwoWay", StringComparison.Ordinal), "Standalone binding redo failed.");
        }
        finally
        {
            window.DataContext = null;
            window.Close();
        }
    }

    private static async Task VerifyMissingBindingOverlayAsync(
        MainWindowViewModel workbench,
        IClassicDesktopStyleApplicationLifetime desktop,
        CSharpSyntaxDiagnosticService semanticService,
        string projectPath,
        string axamlPath,
        string viewModelPath)
    {
        string path = Path.Combine(Path.GetDirectoryName(axamlPath)!, "LoginViewViewModel.Overlay.cs");
        string disk = "namespace Sample; public partial class LoginViewViewModel { }";
        string externalPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "LoginViewViewModel.External.cs");
        string overlayText = disk.Replace("{ }", "{ public string OverlayExisting { get; set; } = \"\"; }", StringComparison.Ordinal);
        string markup = workbench.Editor.Text;
        byte[] sourceBytes = await File.ReadAllBytesAsync(viewModelPath);
        await File.WriteAllTextAsync(path, disk);
        await File.WriteAllTextAsync(externalPath, disk);
        await semanticService.RefreshProjectContextAsync(projectPath);
        await workbench.EditorWorkspace.OpenOrActivateAsync(path);
        EditorTabViewModel overlay = workbench.EditorWorkspace.ActiveTab;
        overlay.Editor.Text = overlayText;
        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
        var designer = workbench.AxamlDesigner;
        designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == "UserNameTextBox");
        var row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayExisting"), "partial C# overlay refresh");
        designer.SetBindingContext([]);
        row.NewMemberName = "OverlayExisting";
        await designer.ApplyBindingRowAsync(row).WaitAsync(TimeSpan.FromMinutes(2));
        Check(workbench.Editor.Text.Contains("{Binding OverlayExisting", StringComparison.Ordinal)
            && !desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
            $"An existing unsaved partial member was not reused: {row.Diagnostic}");
        designer.UndoCommand.Execute(null);
        Check(workbench.Editor.Text == markup, "Overlay binding undo did not restore AXAML.");
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyInfo gate = typeof(MainWindowViewModel).GetProperty(
            "BindingApplyResultAwaiter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        gate.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, Task<AxamlMvvmSemanticResolution>>)(async result =>
        {
            started.TrySetResult();
            await release.Task;
            return result;
        }));
        try
        {
            designer.SetBindingContext([]);
            row.NewMemberName = "LateNewMember";
            Task applying = designer.ApplyBindingRowAsync(row);
            await started.Task.WaitAsync(TimeSpan.FromMinutes(2));
            overlay.Editor.Text = overlayText + "\n";
            overlay.Editor.Text = overlayText;
            await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayExisting"),
                "newer C# context before releasing old apply result");
            release.TrySetResult();
            await applying.WaitAsync(TimeSpan.FromMinutes(2));
            Check(workbench.Editor.Text == markup
                && !desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
                "A post-computation C# ABA request reached review or changed AXAML.");
        }
        finally
        {
            release.TrySetResult();
            gate.SetValue(workbench, null);
        }

        foreach (string scenario in new[] { "options", "tab" })
        {
            if (scenario == "tab")
            {
                overlay.Editor.Text = overlayText + "\n";
                overlay.Editor.Text = overlayText;
            }
            await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayExisting"), $"{scenario} context refresh");
            designer.SetBindingContext([]);
            row.NewMemberName = "Pending" + scenario;
            TaskCompletionSource scenarioStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource scenarioRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gate.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, Task<AxamlMvvmSemanticResolution>>)(async result =>
            {
                scenarioStarted.TrySetResult();
                await scenarioRelease.Task;
                return result;
            }));
            try
            {
                Task applying = designer.ApplyBindingRowAsync(row);
                await scenarioStarted.Task.WaitAsync(TimeSpan.FromMinutes(2));
                if (scenario == "options")
                {
                    var originalMode = row.BindingMode;
                    var originalTrigger = row.UpdateSourceTrigger;
                    row.BindingMode = AxamlBindingMode.OneWay;
                    row.BindingMode = originalMode;
                    row.UpdateSourceTrigger = AxamlBindingUpdateSourceTrigger.LostFocus;
                    row.UpdateSourceTrigger = originalTrigger;
                }
                else
                {
                    await workbench.EditorWorkspace.OpenOrActivateAsync(path);
                    await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
                    await WaitUntilAsync(() => designer.BindingRows.Single(binding => binding.PropertyName == "Text")
                        .AvailableMembers.Contains("OverlayExisting"),
                        "newer tab context before releasing old apply result");
                }

                scenarioRelease.TrySetResult();
                await applying.WaitAsync(TimeSpan.FromMinutes(2));
                Check(workbench.Editor.Text == markup
                    && !desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
                    $"A post-computation {scenario} ABA request reached review or changed AXAML.");
            }
            finally
            {
                scenarioRelease.TrySetResult();
                gate.SetValue(workbench, null);
            }
            row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        }

        await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayExisting"), "C# context after ABA");
        designer.SetBindingContext([]);
        row.NewMemberName = "ReviewNewMember";
        Task reviewTask = designer.ApplyBindingRowAsync(row);
        WorkspaceFileChangeReviewDialog review = await WaitForReviewAsync(desktop, reviewTask, workbench);
        overlay.Editor.Text = overlayText + "\n";
        overlay.Editor.Text = overlayText;
        Click(review, "Apply 2 change(s)");
        Check(!reviewTask.IsCompleted && desktop.Windows.Contains(review),
            "An ABA context change was accepted during review.");
        Click(review, "Cancel");
        await reviewTask.WaitAsync(TimeSpan.FromMinutes(2));
        byte[] currentSourceBytes = await File.ReadAllBytesAsync(viewModelPath);
        Check(workbench.Editor.Text == markup
            && overlay.Editor.Text == overlayText
            && await File.ReadAllTextAsync(path) == disk
            && sourceBytes.SequenceEqual(currentSourceBytes),
            "The stale binding review changed an editor or source file.");

        await WaitUntilAsync(() => row.AvailableMembers.Contains("OverlayExisting"), "C# context after review");
        designer.SetBindingContext([]);
        row.NewMemberName = "DiskConflictMember";
        Task conflictTask = designer.ApplyBindingRowAsync(row);
        WorkspaceFileChangeReviewDialog conflictReview = await WaitForReviewAsync(desktop, conflictTask, workbench);
        string externalSource = await File.ReadAllTextAsync(viewModelPath) + "\n// external change\n";
        await File.WriteAllTextAsync(viewModelPath, externalSource);
        Click(conflictReview, "Apply 2 change(s)");
        Check(!conflictTask.IsCompleted && desktop.Windows.Contains(conflictReview)
            && await File.ReadAllTextAsync(viewModelPath) == externalSource
            && workbench.Editor.Text == markup,
            "The review overwrote a conflicting external source change.");
        Click(conflictReview, "Cancel");
        await conflictTask.WaitAsync(TimeSpan.FromMinutes(2));
        await File.WriteAllBytesAsync(viewModelPath, sourceBytes);

        overlay.Editor.Text = overlayText + "\n";
        overlay.Editor.Text = overlayText;
        await WaitUntilAsync(() => designer.BindingRows.Single(binding => binding.PropertyName == "Text")
            .AvailableMembers.Contains("OverlayExisting"), "C# context before external partial review");
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        designer.SetBindingContext([]);
        row.NewMemberName = "ExternalExisting";
        Task externalTask = designer.ApplyBindingRowAsync(row);
        WorkspaceFileChangeReviewDialog externalReview = await WaitForReviewAsync(desktop, externalTask, workbench);
        string externalPartial = disk.Replace("{ }", "{ public string ExternalExisting { get; set; } = \"\"; }", StringComparison.Ordinal);
        await File.WriteAllTextAsync(externalPath, externalPartial);
        Click(externalReview, "Apply 2 change(s)");
        bool blocked = !externalTask.IsCompleted && desktop.Windows.Contains(externalReview);
        if (blocked)
        {
            Click(externalReview, "Cancel");
        }
        await externalTask.WaitAsync(TimeSpan.FromMinutes(2));
        string resultingSource = await File.ReadAllTextAsync(viewModelPath);
        currentSourceBytes = await File.ReadAllBytesAsync(viewModelPath);
        bool unchanged = sourceBytes.SequenceEqual(currentSourceBytes)
            && workbench.Editor.Text == markup
            && await File.ReadAllTextAsync(externalPath) == externalPartial;
        if (!blocked)
        {
            Check(workbench.WorkspaceFileChangeService.Undo(), "Could not undo the external partial reproduction.");
        }
        await File.WriteAllTextAsync(externalPath, disk);
        Check(blocked && unchanged,
            $"External non-open partial edit was accepted: blocked={blocked}, generated duplicate={resultingSource.Contains("ExternalExisting", StringComparison.Ordinal)}.");

        string linkedPath = Path.Combine(s_root, "Linked.cs");
        string linkedText = await File.ReadAllTextAsync(linkedPath);
        string addedPath = Path.Combine(Path.GetDirectoryName(axamlPath)!, "AddedDuringReview.cs");
        foreach (string scenario in new[] { "added", "removed", "linked" })
        {
            overlay.Editor.Text = overlayText + "\n";
            overlay.Editor.Text = overlayText;
            await WaitUntilAsync(() => designer.BindingRows.Single(binding => binding.PropertyName == "Text")
                .AvailableMembers.Contains("OverlayExisting"), $"{scenario} review context");
            designer.SetBindingContext([]);
            row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
            row.NewMemberName = "External" + scenario;
            Task pendingReview = designer.ApplyBindingRowAsync(row);
            WorkspaceFileChangeReviewDialog inputReview = await WaitForReviewAsync(desktop, pendingReview, workbench);
            if (scenario == "added")
            {
                await File.WriteAllTextAsync(addedPath, "namespace Sample; public partial class LoginViewViewModel { public string Externaladded { get; set; } = \"\"; }");
            }
            else if (scenario == "removed")
            {
                File.Delete(externalPath);
            }
            else
            {
                await File.WriteAllTextAsync(linkedPath, linkedText + "\n// external edit");
            }

            Click(inputReview, "Apply 2 change(s)");
            Check(!pendingReview.IsCompleted && desktop.Windows.Contains(inputReview),
                $"The {scenario} semantic input change was accepted.");
            Click(inputReview, "Cancel");
            await pendingReview.WaitAsync(TimeSpan.FromMinutes(2));
            currentSourceBytes = await File.ReadAllBytesAsync(viewModelPath);
            Check(sourceBytes.SequenceEqual(currentSourceBytes) && workbench.Editor.Text == markup,
                $"The {scenario} semantic input change caused source or AXAML changes.");
            if (scenario == "added")
            {
                File.Delete(addedPath);
            }
            else if (scenario == "removed")
            {
                await File.WriteAllTextAsync(externalPath, disk);
            }
            else
            {
                await File.WriteAllTextAsync(linkedPath, linkedText);
            }
        }

        overlay.Editor.Text = overlayText + "\n";
        overlay.Editor.Text = overlayText;
        await WaitUntilAsync(() => designer.BindingRows.Single(binding => binding.PropertyName == "Text")
            .AvailableMembers.Contains("OverlayExisting"), "external post-result context");
        designer.SetBindingContext([]);
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        row.NewMemberName = "ExternalExisting";
        started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        gate.SetValue(workbench, (Func<AxamlMvvmSemanticResolution, Task<AxamlMvvmSemanticResolution>>)(async result =>
        {
            started.TrySetResult();
            await release.Task;
            return result;
        }));
        try
        {
            Task applying = designer.ApplyBindingRowAsync(row);
            await started.Task.WaitAsync(TimeSpan.FromMinutes(2));
            await File.WriteAllTextAsync(externalPath, externalPartial);
            release.TrySetResult();
            await applying.WaitAsync(TimeSpan.FromMinutes(2));
            currentSourceBytes = await File.ReadAllBytesAsync(viewModelPath);
            Check(workbench.Editor.Text == markup && sourceBytes.SequenceEqual(currentSourceBytes)
                && await File.ReadAllTextAsync(externalPath) == externalPartial
                && !desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
                "A post-computation external partial change reached review or modified files.");
        }
        finally
        {
            release.TrySetResult();
            gate.SetValue(workbench, null);
            await File.WriteAllTextAsync(externalPath, disk);
        }

        await workbench.EditorWorkspace.OpenOrActivateAsync(viewModelPath);
        EditorTabViewModel sourceTab = workbench.EditorWorkspace.ActiveTab;
        string savedSource = sourceTab.Editor.Text;
        string dirtySource = savedSource + "\n// unsaved target edit\n";
        sourceTab.Editor.Text = dirtySource;
        await workbench.EditorWorkspace.OpenOrActivateAsync(axamlPath);
        await WaitUntilAsync(() => designer.BindingRows.Single(binding => binding.PropertyName == "Text")
            .AvailableMembers.Contains("OverlayExisting"), "dirty target context");
        designer.SetBindingContext([]);
        row = designer.BindingRows.Single(binding => binding.PropertyName == "Text");
        row.NewMemberName = "DirtyTargetMember";
        await designer.ApplyBindingRowAsync(row).WaitAsync(TimeSpan.FromMinutes(2));
        currentSourceBytes = await File.ReadAllBytesAsync(viewModelPath);
        Check(sourceTab.Editor.Text == dirtySource
            && sourceBytes.SequenceEqual(currentSourceBytes)
            && workbench.Editor.Text == markup
            && !desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
            "A dirty target source buffer was overwritten or offered for review.");
        sourceTab.Editor.Text = savedSource;
        workbench.EditorWorkspace.TryClose(sourceTab);
        overlay.Editor.Text = disk;
        workbench.EditorWorkspace.TryClose(overlay);
        Console.WriteLine("Missing binding: partial reuse, C# ABA, dirty target and external C# review conflicts verified.");
    }

    private static async Task VerifyVisualBindingAsync(
        MainWindowViewModel workbench,
        IClassicDesktopStyleApplicationLifetime desktop,
        string axamlPath,
        string viewModelPath,
        string controlName,
        string propertyName,
        string kind,
        string replacement)
    {
        string beforeMarkup = await File.ReadAllTextAsync(axamlPath);
        string beforeViewModel = await File.ReadAllTextAsync(viewModelPath);
        var designer = workbench.AxamlDesigner;
        designer.SelectedNode = designer.PreviewRoot!.Children.Single(node => node.StableName == controlName);
        designer.SetBindingContext([]);
        var row = designer.BindingRows.Single(binding => binding.PropertyName == propertyName);
        Check(row.CanEditBinding, $"The generated root DataContext blocked {kind}: {row.BindingExpressionDiagnostic}");
        if (propertyName == "Text")
        {
            row.BindingMode = AxamlBindingMode.OneWay;
            designer.SetBindingContext(
            [
                new AxamlMvvmSemanticMember("UserName", "string", IsCommand: false, IsWritable: true),
            ]);
            Check(row.IsSelectingExistingMember && row.SelectedMember == "UserName"
                && row.BindingMode == AxamlBindingMode.OneWay,
                $"The visual binding row did not retain its edit when the ViewModel context arrived: source={row.MemberSource}, selected={row.SelectedMember}, new={row.NewMemberName}, mode={row.BindingMode}, bound={row.MemberName}.");
            row.BindingMode = AxamlBindingMode.TwoWay;
            designer.SetBindingContext([]);
        }
        row.NewMemberName = replacement;
        Task applying = designer.ApplyBindingRowAsync(row);
        WorkspaceFileChangeReviewDialog review = await WaitForReviewAsync(desktop, applying, workbench);
        Click(review, "Apply 2 change(s)");
        await applying.WaitAsync(TimeSpan.FromMinutes(2));

        string afterMarkup = await File.ReadAllTextAsync(axamlPath);
        string afterViewModel = await File.ReadAllTextAsync(viewModelPath);
        Check(afterMarkup.Contains("{" + kind + " " + replacement, StringComparison.Ordinal)
            && afterViewModel.Contains(replacement == "VisualCommand" ? "private void Visual()" : replacement, StringComparison.Ordinal)
            && workbench.Editor.Text == afterMarkup,
            $"The {kind} visual review did not apply both source edits: {row.Diagnostic}");
        Check(workbench.WorkspaceFileChangeService.Undo()
            && await File.ReadAllTextAsync(axamlPath) == beforeMarkup
            && await File.ReadAllTextAsync(viewModelPath) == beforeViewModel
            && workbench.Editor.Text == beforeMarkup,
            $"The {kind} visual review could not be undone.");
        Check(workbench.WorkspaceFileChangeService.Redo()
            && await File.ReadAllTextAsync(axamlPath) == afterMarkup
            && await File.ReadAllTextAsync(viewModelPath) == afterViewModel
            && workbench.Editor.Text == afterMarkup,
            $"The {kind} visual review could not be redone.");
    }

    private static async Task BuildFixtureAsync(string projectPath, bool restoreOnly = false)
    {
        string dotnetHost = ResolveDotnetHost();
        bool isWindows = OperatingSystem.IsWindows();
        ProcessStartInfo startInfo = new(isWindows ? "powershell.exe" : "bash")
        {
            WorkingDirectory = s_repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (isWindows)
        {
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-Command");
        }

        string[] arguments =
        [
            Path.Combine(s_repositoryRoot, "tools", "build", isWindows ? "dotnet-isolated.ps1" : "dotnet-isolated.sh"),
            restoreOnly ? "restore" : "build",
            projectPath,
            $"-p:HostArtifactRoot={Path.Combine(s_root, "fixture-artifacts")}",
            "--verbosity",
            "quiet",
        ];
        if (isWindows)
        {
            string quotedArguments = string.Join(" ", arguments.Select(
                argument => "'" + argument.Replace("'", "''", StringComparison.Ordinal) + "'"));
            startInfo.ArgumentList.Add($"& {quotedArguments}; exit $LASTEXITCODE");
        }
        else
        {
            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }
        if (Path.IsPathFullyQualified(dotnetHost))
        {
            startInfo.Environment["PATH"] = Path.GetDirectoryName(dotnetHost) + Path.PathSeparator
                + startInfo.Environment["PATH"];
        }
        startInfo.Environment.Remove("MSBuildSDKsPath");
        startInfo.Environment.Remove("MSBuildExtensionsPath");
        startInfo.Environment.Remove("MSBuildExtensionsPath32");
        startInfo.Environment.Remove("MSBuildToolsPath");
        startInfo.Environment.Remove("DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR");
        startInfo.Environment.Remove("DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR");
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the generated MVVM fixture build.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }

            throw;
        }

        string output = (await outputTask) + (await errorTask);
        Check(process.ExitCode == 0, $"The generated ViewModel fixture did not build:{Environment.NewLine}{output}");
    }

    private static string ResolveDotnetHost()
    {
        string? configuredHost = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrWhiteSpace(configuredHost) && File.Exists(configuredHost))
        {
            return configuredHost;
        }

        string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            string rootedHost = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(rootedHost))
            {
                return rootedHost;
            }
        }

        if (OperatingSystem.IsLinux())
        {
            string userHost = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dotnet",
                "dotnet");
            if (File.Exists(userHost))
            {
                return userHost;
            }
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && string.Equals(
                Path.GetFileNameWithoutExtension(processPath),
                "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        return "dotnet";
    }

    private static async Task<WorkspaceFileChangeReviewDialog> WaitForReviewAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        Task generating,
        MainWindowViewModel workbench)
    {
        await WaitUntilAsync(
            () => generating.IsCompleted || desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().Any(),
            "workspace review dialog",
            attempts: 1200);
        WorkspaceFileChangeReviewDialog? review = desktop.Windows.OfType<WorkspaceFileChangeReviewDialog>().SingleOrDefault();
        if (review is null)
        {
            await generating;
            throw new InvalidOperationException(
                $"MVVM generation ended before review: {workbench.Editor.StatusText}{Environment.NewLine}{workbench.Editor.NotificationText}");
        }

        return review;
    }

    private static void Click(Window window, string label)
    {
        Button button = window.GetVisualDescendants().OfType<Button>()
            .Single(candidate => string.Equals(candidate.Content?.ToString(), label, StringComparison.Ordinal));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string description, int attempts = 300)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (condition()) return;
            await Task.Delay(100);
        }

        throw new TimeoutException($"Timed out waiting for {description}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class SmokeApplication : Application
    {
        public static ServiceProvider? Services { get; private set; }

        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            Styles.Add(new StyleInclude(new Uri("avares://AvaloniaEdit/"))
            {
                Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
            });
        }

        public override void OnFrameworkInitializationCompleted()
        {
            IClassicDesktopStyleApplicationLifetime desktop =
                (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
            Services = App.CreateServiceProvider(
                () => desktop.MainWindow,
                userConfigRoot: Path.Combine(s_root, "config"),
                systemConfigRoot: Path.Combine(s_root, "system"));
            desktop.MainWindow = App.CreateMainWindow(Services);
            base.OnFrameworkInitializationCompleted();
        }
    }
}
