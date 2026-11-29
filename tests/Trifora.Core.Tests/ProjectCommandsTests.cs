namespace Trifora.Core.Tests;

/// <summary>Bifora's ProjectCommandsTests.swift.</summary>
public class ProjectCommandsTests
{
    [Fact]
    public void Reads_scripts_in_their_order()
    {
        var json = """
            {
              "name": "web", "version": "1.0.0",
              "config": { "zeta": "z" },
              "scripts": {
                "dev": "vite",
                "build": "tsc && vite build",
                "test:unit": "vitest run --reporter \"dot\"",
                "lint": "eslint ."
              },
              "devDependencies": { "vite": "5" }
            }
            """;
        var scripts = ProjectCommands.OrderedObject("scripts", json);
        Assert.Equal(["dev", "build", "test:unit", "lint"], scripts.Select(s => s.Name));
        Assert.Equal("vitest run --reporter \"dot\"", scripts[2].Value);
        Assert.Empty(ProjectCommands.OrderedObject("scripts", """{"name":"x"}"""));
        Assert.Empty(ProjectCommands.OrderedObject("scripts", "not json"));
    }

    [Fact]
    public void Reads_makefile_targets()
    {
        var makefile = "CC := clang\nPREFIX ?= /usr/local\n.PHONY: all test clean\n\nall: build ## Build everything\nbuild: main.o\n\tcc -o app main.o\n"
            + "%.o: %.c\n\tcc -c $<\ntest install:: build\ndebug: CFLAGS = -g\n# a comment: not a target\nclean:\n\trm -f app\nbuild: more\n";
        var targets = ProjectCommands.MakeTargets(makefile);
        Assert.Equal(["all", "build", "test", "install", "clean"], targets.Select(t => t.Name));
        Assert.Equal("Build everything", targets[0].Comment);
        Assert.Null(targets[1].Comment);
    }

    [Fact]
    public void Reads_just_recipes()
    {
        var justfile = """
            set shell := ["zsh", "-c"]
            version := "1.0"
            alias b := build

            # Build the app
            build:
                swift build

            # Needs a target
            deploy target:
                ./deploy {{target}}

            serve port="8080":
                python -m http.server {{port}}

            _helper:
                echo hidden

            [private]
            secret:
                echo hidden

            @test *args:
                swift test {{args}}
            """;
        var recipes = ProjectCommands.JustRecipes(justfile);
        Assert.Equal(["build", "serve", "test"], recipes.Select(r => r.Name));
        Assert.Equal("Build the app", recipes[0].Comment);
        Assert.Null(recipes[1].Comment);
    }

    [Fact]
    public void Finds_the_commands_of_a_folder_and_of_those_above()
    {
        using var box = new Sandbox();
        box.Dir("repo/.git");
        box.File("repo/Makefile", "check:\n\techo ok\n");
        box.File("repo/pnpm-lock.yaml", "");
        box.File("repo/web/package.json", """{"scripts":{"dev":"vite","build":"vite build"}}""");
        box.File("repo/web/src/main.ts", "");
        box.File("repo/tool/Package.swift", """
            let package = Package(name: "Tool", targets: [
                .executableTarget(name: "tool"), .executableTarget(name: "helper"), .testTarget(name: "ToolTests"),
            ])
            """);
        box.File("repo/cli/Cargo.toml", "");
        box.File("repo/svc/go.mod", "module x");
        box.File("repo/svc/main.go", "package main");
        box.File("repo/app/App.csproj", "");
        box.File("repo/two/A.csproj", "");
        box.File("repo/two/All.sln", "");
        var root = box.PathOf("repo");
        Assert.Equal(root, ProjectCommands.RepositoryRoot(box.PathOf("repo/web/src")));

        // From a folder inside the package: its scripts, then the Makefile above.
        var fromSource = ProjectCommands.Groups(box.PathOf("repo/web/src"), root);
        Assert.Equal(["package.json", "Makefile"], fromSource.Select(g => g.Source));
        Assert.Equal("pnpm", fromSource[0].Tool);
        Assert.Equal(["pnpm run dev", "pnpm run build"], fromSource[0].Commands.Select(c => c.Command));
        Assert.Equal("web", Path.GetFileName(fromSource[0].Commands[0].Directory));
        Assert.Equal("vite", fromSource[0].Commands[0].Detail);
        Assert.Equal(["make check"], fromSource[1].Commands.Select(c => c.Command));
        // Without a repository only the folder itself counts.
        Assert.Empty(ProjectCommands.Groups(box.PathOf("repo/web/src"), null));

        Assert.Equal(["swift build", "swift test", "swift build -c release", "swift run tool", "swift run helper"],
            ProjectCommands.GroupsIn(box.PathOf("repo/tool"))[0].Commands.Select(c => c.Command));
        Assert.Equal(["cargo build", "cargo check", "cargo test", "cargo run"], ProjectCommands.GroupsIn(box.PathOf("repo/cli"))[0].Commands.Select(c => c.Command));
        Assert.Equal("go run .", ProjectCommands.GroupsIn(box.PathOf("repo/svc"))[0].Commands[^1].Command);
        Assert.Equal(["dotnet build", "dotnet test", "dotnet run"], ProjectCommands.GroupsIn(box.PathOf("repo/app"))[0].Commands.Select(c => c.Command));
        Assert.Equal(
            ["dotnet build All.sln", "dotnet test All.sln", "dotnet build A.csproj", "dotnet test A.csproj", "dotnet run --project A.csproj"],
            ProjectCommands.GroupsIn(box.PathOf("repo/two"))[0].Commands.Select(c => c.Command));
    }

    [Fact]
    public void Chooses_the_package_manager()
    {
        using var box = new Sandbox();
        box.File("a/package.json", """{"packageManager":"yarn@4.1.0"}""");
        box.File("b/package.json", "{}");
        box.File("b/bun.lock", "");
        box.File("c/package.json", "{}");
        string Manager(string folder) => ProjectCommands.PackageManager(box.Read(folder + "/package.json") ?? "", box.PathOf(folder), box.PathOf(folder));
        Assert.Equal("yarn", Manager("a"));
        Assert.Equal("bun", Manager("b"));
        Assert.Equal("npm", Manager("c"));
    }

    [Fact]
    public void Quotes_names_for_the_shell_that_runs_them()
    {
        using var box = new Sandbox();
        box.File("web/package.json", """{"scripts":{"it's":"echo"}}""");
        Assert.Equal("npm run 'it'\\''s'", ProjectCommands.GroupsIn(box.PathOf("web"))[0].Commands[0].Command);
        Assert.Equal("npm run 'it''s'", ProjectCommands.GroupsIn(box.PathOf("web"), quote: ShellQuote.PowerShell)[0].Commands[0].Command);
    }
}
