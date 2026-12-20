## Summary
Briefly describe what this pull request changes and why.

## Type of Change
- [ ] Bug fix
- [ ] Feature / enhancement
- [ ] Documentation / repository hygiene
- [ ] Tests only

## Checklist
- [ ] Compiles cleanly with `powershell -ExecutionPolicy Bypass -File .\build.ps1` (C# 5 / `.NET Framework 4.8`, zero external dependencies)
- [ ] All automated self-tests pass (`SELF-TESTS COMPLETE: ... PASSED, 0 FAILED`)
- [ ] No real machine GUIDs, usernames, absolute personal paths, logs, `config.json`, `state.json`, or binaries are included
- [ ] Respects user choices (never relaunches closed FxSound, never overrides user-disabled state, `switchCommunicationsRole` remains opt-in)
- [ ] Documentation updated (`README.md`, `KNOWN-LIMITATIONS.md`, or `CHANGELOG.md`) if behavior changed

## Verification Performed
Clearly separate **automated unit tests** from **live physical hardware tests**. Do not claim physical scenarios passed unless actually tested.

- **Automated tests:**
- **Physical hardware tests (or "Not performed"):**
