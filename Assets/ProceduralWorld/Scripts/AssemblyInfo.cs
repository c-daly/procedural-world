using System.Runtime.CompilerServices;

// Lets the PlayMode/EditMode test assembly see internal members of the runtime
// ProceduralWorld.Life assembly. Keep this string in sync with the test asmdef name.
[assembly: InternalsVisibleTo("ProceduralWorld.Life.Tests")]
