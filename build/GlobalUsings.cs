// The namespaces the SDK adds to a project with ImplicitUsings, which this build project does not enable. build/TestShards.cs and
// build/VersionSwitches.cs are also compiled into tests/DataStudio.Marten.Tests, where these four are implicit usings and a written one is an
// unnecessary using (IDE0005, an error there), so those two files do not write them and the build project gets them here.
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
