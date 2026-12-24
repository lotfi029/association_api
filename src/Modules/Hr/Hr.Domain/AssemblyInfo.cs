using System.Runtime.CompilerServices;

// Every type in Hr.Domain is internal (H1's correction - nothing here needs to be public; only
// Hr.Contracts is the module's public surface). Grants are to this module's own sibling projects
// only, never another module's - adding-a-module.md's rule 3: "your InternalsVisibleTo grants
// only ever name your OWN module's sibling/test projects."
[assembly: InternalsVisibleTo("Hr.Infrastructure")]
[assembly: InternalsVisibleTo("Hr.Application")]

// OP-71: the domain unit tests (no database).
[assembly: InternalsVisibleTo("Hr.Domain.Tests")]
