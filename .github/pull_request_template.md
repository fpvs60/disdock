## What and why

## Checks
- [ ] `app\test.ps1` passes (French and English UI self-test included) if the app changed
- [ ] `go vet ./... && go test ./...` passes if the agent changed
- [ ] New visible texts use `L.T("français","English")`
- [ ] CHANGELOG.md updated under *Unreleased* for user-visible changes
