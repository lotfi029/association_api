using System.Resources;

// Arabic is the neutral culture project-wide (CLAUDE.md's Arabic-first rule; FR v2 §22: "Arabic
// is the neutral culture"). This makes ErrorMessages.resx (no culture suffix) the Arabic resource
// set and tells ResourceManager it never needs to probe for a redundant "ar" satellite assembly -
// the neutral set already IS Arabic.
[assembly: NeutralResourcesLanguage("ar")]
