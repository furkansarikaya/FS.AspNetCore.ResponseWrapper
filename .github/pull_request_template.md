## What and why

<!-- What does this change, and why? Link the issue: Fixes #123 -->

## Checklist

- [ ] Tests cover the change; a bug fix has a regression test that fails without it
- [ ] Tests use the fake clock (`FakeTimeProvider`); no real `Task.Delay`, `Thread.Sleep` or real-time timeouts
- [ ] `dotnet test -c Release` passes and the coverage gates pass locally (see CONTRIBUTING.md)
- [ ] Public API has XML documentation
- [ ] `docs/`, README and CHANGELOG.md are updated if behavior or public API changed (breaking changes also go in the migration guide)
- [ ] Package versions changed only in `Directory.Packages.props`; add-on packages use the core public API only
