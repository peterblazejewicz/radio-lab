# Contract: asset manifest (`deploy/assets.json`)

A tracked data file with public URLs and SHA-256 values only, no lab value (FR-027). Read by
`tools/fetch-assets.cs` and, as an embedded resource, by the speech host's start-up check
(FR-013).

```json
{
  "version": 1,
  "assets": [
    {
      "name": "kokoro-en-v0_19",
      "url": "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-en-v0_19.tar.bz2",
      "sha256": "912804855a04745fa77a30be545b3f9a5d15c4d66db00b88cbcd4921df605ac7",
      "format": "tar.bz2",
      "target": "model",
      "files": [
        { "from": "kokoro-en-v0_19/model.onnx", "sha256": "<pinned at implement>" },
        { "from": "kokoro-en-v0_19/voices.bin", "sha256": "<pinned at implement>" },
        { "from": "kokoro-en-v0_19/tokens.txt", "sha256": "<pinned at implement>" },
        { "from": "kokoro-en-v0_19/LICENSE", "sha256": "<pinned at implement>" }
      ]
    },
    {
      "name": "espeak-ng-data",
      "url": "https://www.nuget.org/api/v2/package/com.github.csukuangfj.piper.phonemize/1.6.1",
      "sha256": "c8a5c90a744945c885779d77f37a3c3f7e71d3bab0dbe7936920dde11a9edde4",
      "format": "zip",
      "target": "espeak-ng-data",
      "tree": { "from": "contentFiles/any/any/espeak-ng-data/", "sha256": "<pinned at implement>" }
    }
  ]
}
```

Rules:

- Only the listed `files` and the `tree` are extracted; everything else in an archive is ignored
  (the model tarball's own `espeak-ng-data` is never extracted).
- The archive hash is checked before extraction; each file hash and the tree hash after it. Any
  mismatch stops the tool with a non-zero exit and leaves no extracted file (SC-011).
- Tree hash: SHA-256 over the lines `<relative path with '/'>\t<file sha256>\n`, sorted by path
  (ordinal).
- The destination folder comes from the command line or the environment, never from the
  manifest. `target` names a sub-folder.
- The `<pinned at implement>` values are computed once from the verified archives and
  committed with the manifest.
