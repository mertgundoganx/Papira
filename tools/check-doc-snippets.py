#!/usr/bin/env python3
"""Compiles the complete C# examples of README.md and docs/*.md against the library in this repository.

A csharp block is a complete example when it has a "using Papira;" line of its own; what it shows has to
build as the whole Program.cs of a new console project. Blocks without that line are fragments and are
left alone. Needs the .NET SDK and nothing else:

    python3 tools/check-doc-snippets.py
"""
import pathlib
import re
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
BLOCK = re.compile(r"^```csharp\n(.*?)^```", re.M | re.S)
PROJECT = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{ROOT / 'src/Papira/Papira.csproj'}" />
  </ItemGroup>
</Project>
"""


def main():
    with tempfile.TemporaryDirectory(prefix="papira-snippets-") as folder:
        folder = pathlib.Path(folder).resolve()
        projects = []
        for document in [ROOT / "README.md", *sorted((ROOT / "docs").glob("*.md"))]:
            text = document.read_text(encoding="utf-8")
            for match in BLOCK.finditer(text):
                if not re.search(r"^using Papira;", match[1], re.M):
                    continue

                line = text.count("\n", 0, match.start()) + 2
                name = f"{document.stem}-line-{line}"
                project = folder / name / f"{name}.csproj"
                project.parent.mkdir()
                project.write_text(PROJECT, encoding="utf-8")
                (project.parent / "Program.cs").write_text(match[1], encoding="utf-8")
                projects.append(project)

        if not projects:
            sys.exit("No complete example was found; the pattern or the documents have changed.")

        # One build of all of them, so that the library is built once.
        references = "".join(f'<ProjectReference Include="{project}" />' for project in projects)
        traversal = folder / "all" / "all.csproj"
        traversal.parent.mkdir()
        traversal.write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>'
            f"<ItemGroup>{references}</ItemGroup></Project>",
            encoding="utf-8")
        result = subprocess.run(["dotnet", "build", str(traversal), "-v", "quiet", "--nologo"], cwd=folder)
        if result.returncode != 0:
            sys.exit("An example in the documentation does not compile; the project is named after its file and line.")

        print(f"{len(projects)} examples compile: {', '.join(project.stem for project in projects)}")


if __name__ == "__main__":
    main()
