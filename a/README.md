# Albuminator

A cross-platform Avalonia app for preparing and viewing photo albums. Creation analyzes photos, finds duplicates, selects group winners, and ranks the resulting album items.

Requires the .NET 10 SDK. Build and run the desktop app, and run the shared tests, from this directory:

```powershell
dotnet build Albuminator.Desktop
dotnet run --project Albuminator.Desktop
dotnet test Albuminator.Tests
```

The solution contains five projects:

| Project | Purpose |
| --- | --- |
| [Albuminator](./Albuminator/Albuminator.csproj) | Shared views, view models, application logic, and services; targets .NET 10. |
| [Albuminator.Desktop](./Albuminator.Desktop/Albuminator.Desktop.csproj) | Windows, macOS, and Linux startup. |
| [Albuminator.Android](./Albuminator.Android/Albuminator.Android.csproj) | Android activity and packaging; targets .NET 10 for Android, API 23+. |
| [Albuminator.IOS](./Albuminator.IOS/Albuminator.IOS.csproj) | iPhone/iPad app delegate and packaging; targets .NET 10 for iOS, iOS 13+. |
| [Albuminator.Tests](./Albuminator.Tests/Albuminator.Tests.csproj) | Shared unit and headless Avalonia tests. |

Android builds require the .NET Android workload, Android SDK, and a supported JDK. iOS packaging requires the .NET iOS workload and a Mac with a compatible Xcode installation and signing setup. Install the relevant workloads using `dotnet workload restore` for the platform project, then build:

```powershell
dotnet build Albuminator.Android
dotnet build Albuminator.IOS
```

`dotnet build Albuminator.sln` builds all projects and requires both mobile toolchains. The mobile startups host the shared screen using Avalonia's single-view lifetime; the desktop startup uses a window. The current album workflow uses local filesystem paths; mobile document-provider storage integration remains future work.

Enter an album name and an image filename prefix (default **img_**), use **Add…** to select pictures, and select pictures in the list to **Remove** them. Multiple selection, range selection, and Ctrl/Cmd+A are supported. **Browse…** selects the parent directory. **Create…** creates a subdirectory named exactly after the album, copies the photos into its `img` directory, then analyzes those copies and saves `manifest.json`. Existing albums are never overwritten. Empty albums are allowed and contain an empty `pictures` array. Source pictures remain untouched.

Copied photos use `{prefix}{yyyyMMddHHmmss}{IIII}{ext}` names, for example `img_202611290915300000.MP.jpeg`. The timestamp comes from EXIF capture metadata, falling back to file modification time, then the preceding picture's timestamp. If even the first picture has no usable time, the naming fallback is `19700101000000`. Camera wall-clock times are preserved for naming; modification times use the local filesystem time. Photos are ordered by metadata time or modification time when both sides have one, then by filename and full path. The four-digit counter starts at `0000` for each second, across extensions; compound `.MP.jpeg` suffixes and extension casing are preserved. More than 10,000 photos in one second produces an actionable error rather than overwriting a file. Copies preserve original bytes, embedded metadata, and modification times.

All photos are copied before any AI request is submitted. Once copying finishes, descriptions, image verification, and restart/resume use only the album's copies; originals can be moved or deleted. The existing `originalPath` manifest field now contains an album-relative path such as `img/img_202611290915300000.MP.jpeg`, allowing the completed album directory to move independently. Each photo also receives a separate `imageId`, the zero-based index in ordinal filename order padded to four digits (`0000`, `0001`, …). This readable ID stays the same when sorting or filtering; internal AI/checkpoint identities remain separate.

Successful creation opens the album gallery. **Open album…** reopens a completed album directory without contacting AI. The gallery shows multiple photos per row, with duplicate groups collapsed to their best photo and a small stacked-preview badge showing the group's size. Compact ID badges remain visible during fast scrolling; titles and new thumbnail loading resume after scrolling slows or stops. There is no photo selection mode in the gallery.

Sort by **Variety**, **Quality** (the tournament order), **Image ID**, or **Capture time**. Capture sorting compares known offsets as instants, then orders times with unknown timezones separately; missing/invalid times come last. **Filter** groups the four dimension filters in one menu; selected categories across dimensions are combined, using the displayed group's best photo. **Clear filters** restores all album items.

Open a thumbnail to view the photo. Click/tap the image or background to hide/show controls. Desktop viewing supports pointer-anchored wheel zoom, drag to pan, a zoom slider, arrow-key navigation and Escape to close. Touch supports pinch zoom and pan; at fit size a horizontal swipe navigates with a circular control at the gesture origin. The duplicate strip browses members of the current group. The photo menu offers **Set as best** and **Remove from duplicates**; removing a member makes it a singleton and places it beside its former group in each rank order. A group reduced to one photo becomes a singleton. These edits preserve image files and AI spending, update the manifest atomically, and recover an interrupted commit from `process` on reopening. They do not call AI or rerank the album.

Configure [appsettings.json](./appsettings.json) before creating an album with pictures:

```json
{
  "openAi": {
    "apiKey": "<SECRET>",
    "model": "gpt-6-luna",
    "imageMaxDimension": 768,
    "maxOutputTokens": 1536
  },
  "duplicateDiscovery": {
    "batchSize": 200,
    "reductionThreshold": 0.8,
    "minIterations": 3,
    "maxIterations": 10,
    "lowProgressIterations": 2,
    "maxRequestBytes": 256000,
    "maxOutputTokens": 16384
  },
  "duplicateVerification": {
    "batchSize": 40,
    "imageMaxDimension": 512,
    "minMergeIterations": 1,
    "maxMergeIterations": 2,
    "maxRepairIterations": 2,
    "reductionThreshold": 0.8,
    "maxRequests": 200,
    "maxImageInputs": 8000,
    "maxOutputTokens": 4096,
    "maxRequestBytes": 8000000
  },
  "bestPictureSelection": {
    "batchSize": 40,
    "imageMaxDimension": 512,
    "maxOutputTokens": 128,
    "maxRequestBytes": 8000000
  },
  "categoryNormalization": {
    "batchSize": 3000,
    "extractionBatchSize": 100,
    "maxInputTokens": 128000,
    "maxOutputTokens": 96000,
    "estimatedOutputTokensPerItem": 24,
    "maxRequestBytes": 1000000,
    "minIterations": 3,
    "maxIterations": 10,
    "lowProgressIterations": 2,
    "reductionThreshold": 0.8,
    "examplesPerCategory": 3
  },
  "globalRanking": {
    "batchSize": 5,
    "imageMaxDimension": 512,
    "maxOutputTokens": 512,
    "maxRequestBytes": 8000000,
    "minRounds": 3,
    "maxRounds": 6,
    "stableRounds": 2,
    "topK": 100,
    "topOverlapThreshold": 0.9,
    "maxMedianMovementFraction": 0.02,
    "windowBatches": 5,
    "pairingAttempts": 8,
    "mainSubjectPenalty": 0.35,
    "sceneTypePenalty": 0.15,
    "visualCharacterPenalty": 0.10,
    "conditionsPenalty": 0.05,
    "maxPromotionFraction": 0.25
  },
  "aiSpending": {
    "pricingModel": "gpt-6-luna",
    "inputUsdPerMillionTokens": 0.05,
    "cachedInputUsdPerMillionTokens": 0.005,
    "cacheWriteUsdPerMillionTokens": 0.0625,
    "outputUsdPerMillionTokens": 0.25,
    "firstWarningUsd": 3,
    "warningStepUsd": 1,
    "longContextThresholdTokens": 272000,
    "longContextInputMultiplier": 2,
    "longContextOutputMultiplier": 1.5,
    "billingMultiplier": 1
  },
  "processing": {
    "maxBatchRequests": 100,
    "maxBatchBytes": 16000000,
    "pollIntervalSeconds": 15,
    "maxInvalidResponseRetries": 5
  }
}
```

Replace the placeholder key locally. Desktop builds copy the settings alongside the executable, where they can also be edited without rebuilding. Mobile builds embed the same settings in the shared assembly. Configuration is loaded when a nonempty album is created; credentials are never written to the album or Batch request files.

AI inputs are metadata-free JPEGs with EXIF rotation and reflection applied to the pixels. Aspect ratio is preserved and the longest side equals the configured size, including upscaling small inputs. The model describes the visible scene and composition, optionally notes genuinely unusual details, and gives a short professional photography report without scores or comparisons. Its rotation is an **additional clockwise correction** of `0`, `90`, `180`, or `270` degrees after EXIF normalization. It is instructed to assume the supplied picture is upright when uncertain, with an even stronger prior when the source has valid orientation metadata, including an upright tag.

The photography checklist also evaluates whether portrait or landscape framing supports the subject, composition, visual flow, mood and photographic intent. This is a compositional judgment; an otherwise upright image is not rotated merely to change its frame orientation. The same quality checklist is shared with best-picture selection.

Each analysis includes a brief `title` (usually five to fifteen words, at most 200 characters) and a separate detailed `description`. The description aims to reconstruct the particular frame: viewpoint, framing and cropping, subject appearance and placement, foreground/background relationships, setting, leading lines, light and color. It usually spans four to seven sentences, adjusted to the scene's complexity, and avoids invented details, generic praise, and photography critique. The title summarizes the subject or setting and a distinctive cue; a subject name and lighting alone are insufficient for the full description.

The first image-analysis response also includes `dimensions`, with `mainSubject`, `sceneType`, `visualCharacter` and `conditions` arrays. A **dimension** is an attribute; a **category** is a concrete normalized value within that dimension. Each array contains up to four short phrases of at most 160 characters, with the dominant main subject first. Unknown dimensions use empty arrays. Original phrases are preserved even after categories are assigned. Newly created processes require this six-field analysis response; older saved five-field results are accepted only for legacy checkpoints, with missing dimensions extracted from saved descriptions in text-only batches. Compatible pending legacy photo jobs are reused rather than resubmitted merely because the schema gained dimensions.

Category normalization runs immediately after photo analysis. It sends all original dimension values to AI without local deduplication, regex, substring, full-text or similarity matching. Independent dimensions share Batch waves, with up to 3,000 values per request and separate input/output/byte limits. Token sizing uses the decoded model text and schema, not transport JSON escaping; it is an estimate, with actual usage tracked afterward. Output sizing reserves `estimatedOutputTokensPerItem` plus request overhead. Oversized requests are split before submission. The 96,000-token output allowance is independent of the smaller image-analysis and image-comparison output caps.

AI returns shared categories with readable labels, concise definitions and source assignments. Compound values may belong to multiple categories. Subsequent shuffled passes reconcile categories from different batches, using canonical labels, definitions and a bounded number of original examples while keeping all source relationships locally. Synonyms may merge; related concepts retain their distinctions. A final global reconciliation pass takes precedence over the 0.8 reduction threshold whenever the remaining vocabulary fits. Otherwise configurable minimum/maximum iterations and consecutive low-progress limits bound work. If a limit stops reconciliation early, the result is explicitly `partial`, with usable assignments and preserved raw values. All four dimension states commit together after a completed wave, allowing partial Batch results to replay without repeated paid requests.

The manifest stores the shared category dictionary in `categoryNormalization.categories` and category references in each picture's `categoryIds`, keyed by dimension. These references support ordinary offline filtering; no AI call is required to filter already normalized pictures. This change prepares filtering data without introducing a new viewer UI.

Before removing metadata, Albuminator extracts the EXIF original capture timestamp and GPS coordinates. Available time and location are sent explicitly as text alongside the image to help disambiguate lighting and setting. They are supporting evidence: camera clocks may be wrong, GPS identifies the camera rather than the subject, and landmark names require matching visual evidence. No map or landmark lookup is performed. Photography quality and orientation remain based on the supplied pixels. Other embedded metadata and source paths are not sent to the model.

Each manifest item preserves the same time and location sent to AI alongside its report. `timestamp` is an ISO 8601 string, including fractional seconds (up to seven digits) and the original UTC offset when available. A metadata timestamp without an offset retains its unknown timezone. Missing or invalid metadata timestamps fall back to the preserved file modification time, represented in UTC with `Z`. A timestamp is `null` only when neither source is available. Incomplete or invalid GPS coordinates are `null`. `location` contains signed decimal-degree `latitude` and `longitude`. `originalRotation` records the clockwise EXIF correction in degrees, defaulting to `0` for absent or invalid orientation. `originalMirrored` preserves EXIF reflection: horizontally reflect the source pixels first, then apply `originalRotation`. `relativeRotation` replaces the previous `rotation` field and records only the additional AI correction after that normalization.

The [OpenAI Batch API](https://developers.openai.com/api/docs/guides/batch) processes independent picture requests in JSONL uploads. Production creation runs one bounded batch at a time: by default at most 100 requests or 16 MB, controlled by `processing`. This keeps queued work and spending predictable instead of submitting an entire album ahead of the progress display. Jobs may take up to 24 hours. The progress bar shows known phase completion and becomes indeterminate while work cannot yet be measured; status text shows current work and estimated spending.

Before provider upload, request lines and the description/image items inside each request are shuffled. Provider request IDs and model-visible photo/group IDs are opaque random aliases; filenames, manifest indices, and chronological order are not exposed as identity/order anchors. Image labels stay attached to their pixels, and validation anchors are identified explicitly wherever they land in the shuffled input. Time/location still travel with the correct item. Time/location/random discovery ordering chooses which items share a batch; it does not determine their presentation order. Salted random presentation and reverse mappings are saved under `process`, so retries and restart reuse the same presentation and existing jobs. Returned member, representative and anchor references are mapped back to stable album IDs, with normal validation rejecting unknown or repeated identities. Jobs submitted by older versions are reused with their existing presentation.

Creation reserves a new album directory and saves durable checkpoints under `{album_directory}/process`. The image naming plan, each completed copy, finished photo analysis, AI result, job identifier, operation phase and spending receipt are written safely before advancing. Copying uses bounded streams and temporary files committed by rename. Resume skips completed copies and needs originals only for pictures still awaiting import. Requests and results are stored on disk, not as album-sized image buffers. Checkpoints contain normalized image request payloads and private photo descriptions/metadata, but no API credentials. The manifest is committed when creation finishes; `project.json` retains project identity and spending totals afterward. Successful creation removes temporary process data.

**Pause** saves the current checkpoint and exits the application. Closing the window during creation also pauses. Pending remote jobs are retained and can finish while the app is closed. On restart, the most recent unfinished project is restored with a **Resume** button; **Open unfinished album…** can select another album directory. Resume reuses completed analyses and downloaded results and reconnects to saved jobs. Missing or invalid AI results are retried selectively; already successful requests are not resubmitted. Interrupted Batch submissions are looked up by their input file ID. If their outcome cannot be resolved, a recovery dialog explains the potential extra charge before allowing a resubmission.

**Cancel** first asks for confirmation. It then attempts to cancel pending remote jobs, removes the process data and deletes the owned unfinished album directory, preserving the original source pictures. Network cleanup is best effort and does not refund charges already incurred. Unexpected errors retain checkpoints and show Resume instead of deleting progress. A process lease prevents simultaneous resumption by two app instances. Resume rejects changed album copies, and changed originals only when they are still waiting to be copied, rather than silently combining old analysis with new pixels. Restore the affected file, or cancel and start a new project.

After picture analysis, album creation finds **candidate duplicate groups** from the saved descriptions, timestamps and locations. This second phase sends text only and uses the same configured model and Batch API. It groups up to `batchSize` items per request: an item is either a single picture or a group from an earlier iteration. The first iteration sorts by time, the second by latitude/longitude, and every subsequent iteration reshuffles randomly. Known timestamp offsets are compared in UTC; times with unknown offsets are ordered separately without assuming the computer's timezone. Missing timestamps and locations remain eligible for comparison.

Every discovery item sends `timestamp` and `location` alongside its original representative description and any group summary. For an existing group these are the selected representative photo's values, used for sorting as well as model context; they are not a geographic average or a time range covering all members. Choosing a new representative carries that photo's metadata forward unchanged. Values remain `null` when the representative lacks them, even if another member has metadata; all members' individual metadata remain in the manifest. The prompt explicitly explains this scope.

The same scene in different weather or at different times of day must stay separate, including sunny/rainy, clear/foggy, snow-covered/snow-free, day/night and dawn/midday views. Photo descriptions capture visible weather and lighting cues, and group summaries are instructed to preserve those distinctions through later iterations. A different timestamp alone does not establish different conditions, and absent weather or lighting evidence must not be invented.

Each iteration measures `outputItemCount / inputItemCount` across all its requests, counting an existing group as one item. A ratio **strictly below** `reductionThreshold` counts as strong progress and resets the low-progress counter. Once `minIterations` is reached, discovery stops after `lowProgressIterations` consecutive ratios at or above the threshold. It always stops at `maxIterations`, and stops earlier if at most one item remains. With the defaults, a run with no matches still performs the time, location and first random iteration before stopping. Iterations depend on the previous iteration's results and can each involve Batch waiting time.

`maxRequestBytes` caps the UTF-8 size of each complete text request; conservative packing may split a batch before reaching its item limit. This bounds context size without guessing a token count or truncating descriptions. The allowed ranges are 2–1000 items, a reduction threshold greater than zero and at most one, 1–100 iterations with minimum no greater than maximum, a low-progress window from one to the maximum iterations, and 32000–512000 request bytes. Original descriptions and group summaries are stored temporarily on disk, with only membership, metadata and file offsets retained between requests. Each group keeps an unchanged original representative description alongside its current summary. Unmatched items are always retained. Comparisons across batches are heuristic and may miss matches.

Image verification follows candidate discovery. Groups of up to `duplicateVerification.batchSize` pictures are partitioned in one image request into duplicate groups, singletons and uncertain pictures. Larger candidates are partitioned in bounded image batches, then representatives are compared in reshuffled batches to propose cross-batch merges. Each proposed merge is checked against its actual members using an anchor plus at most `batchSize - 1` candidates per request. Rejected and uncertain members are partitioned together again, so they can form a second large duplicate group. The previous directly checked fragments are retained until an entire replacement has been checked successfully; a limit halfway through cannot promote an unverified merge.

Verification inputs have a longest side of `imageMaxDimension` (512 by default), preserve aspect ratio, remove embedded metadata, and apply both original EXIF orientation/reflection and the additional AI rotation. Opaque IDs and individual capture metadata accompany the images. Earlier text groups are explicitly treated as potentially wrong. Different weather, times of day and meaningful poses/actions remain separate. Ambiguous images stay unresolved at this resolution; verification does not automatically retry at higher resolution, rank quality or delete photos.

Verification favors low and predictable token use over exhaustive matching. `maxRequests` (200) and `maxImageInputs` (8000) apply across the entire album, counting repeated anchors and representatives. At most two representative-comparison passes and two repair cycles run by default. Once all remaining representatives fit in one request, they are compared together once and no additional discovery pass is needed. Otherwise, after `minMergeIterations`, comparison stops when the output/input item ratio is at least `reductionThreshold`. Representatives count toward the 40-image limit. The default output cap is 4096 tokens including reasoning. Completed, directly checked groups are retained when an algorithm limit is reached; other pictures remain explicitly unresolved. These limits are algorithm safeguards, not dollar caps.

Best-picture selection follows verification and chooses one winner in each **verified** duplicate group. The first comparison uses up to `bestPictureSelection.batchSize` members (40 by default), then its winner faces up to `batchSize - 1` previously unseen members. This repeats once through the group, without all-pairs comparisons or extra ranking passes. For a group of `M` pictures and comparison size `N`, there are `ceil((M - 1) / (N - 1))` comparisons and `M + comparisons - 1` image presentations. At the defaults a 3,000-picture group uses 77 comparisons and 3,076 image presentations. Group member order is shuffled and saved; each request's image order and IDs are independently randomized before upload. Independent groups share Batch jobs in comparison waves; later comparisons within a group must wait for its previous winner. The result is a tournament choice and can depend on comparison order, rather than an exhaustive global ranking.

Selection images have a longest side of 512px by default, with EXIF orientation/reflection and the additional AI correction already applied. Each image's scene description, interesting-details description, quality report and rotation information travel with it as fallible helpers. The prompt prioritizes the actual pixels, using the shared photographic-quality checklist. Genuine interesting details give only a slight advantage between otherwise comparable pictures and cannot outweigh problems such as an uneven horizon, overexposure, blur or distracting artifacts. The model returns only `{"bestPictureId":"…"}`: no reasons, scores, alternatives or rankings. The default output cap is 128 tokens, with reasoning disabled; image size, comparison size, output cap and request-byte limit are configurable in `bestPictureSelection`.

Each winner and the entire current comparison wave are checkpointed under `process/selection`. Pause, restart, quota recovery, spending alerts and selective invalid-response retries work the same as in earlier stages. Replaying a partly completed wave retains its original Batch requests and avoids resubmitting paid work. Earlier stages are reused; original source files are not required. Singletons and unresolved pictures are excluded from best-in-group selection. Group representatives continue to describe the typical scene and are kept separate from quality winners. Selection never deletes photos.

Global ranking then treats each resolved duplicate group as one logical item, represented by its winner. Every other picture participates individually, including unresolved pictures, so verification limits cannot discard photos. Comparisons use the same normalized 512px images, descriptions, interesting details, quality reports and rotation context as winner selection. The model returns only an ordered ID array, with every candidate exactly once and no scores or reasons.

The tournament starts with random batches of five, then compares nearby standings through overlapping randomized windows. Several bounded pairing attempts prefer fewer repeated opponents. Smaller batches are balanced and their internal points scaled to the same range as full batches; there is no opponent-strength correction. Points are bookkeeping only. A round's plan is saved before submission, individual responses are saved as they arrive, and cumulative points commit exactly once after the whole round finishes. Restart reuses the same pending requests and cannot add points twice.

Ranking runs for at least three rounds and at most six by default. It can stop after two consecutive stable rounds when top-100 overlap is at least 90% and median rank movement is at most 2% of the item count. A set fitting in one comparison completes after that comparison. These are approximate stopping heuristics, not a guarantee of an exact subjective order. All independent comparisons in a round use bounded Batch uploads. Tournament state and results are checkpointed under `process/ranking`.

Each item receives two zero-based integer positions: `tournamentRank` and `varietyRank`. The latter is computed locally from normalized categories across the whole selected prefix, using the winning photo's categories for a group. Repetition penalties are strongest for main subjects, followed by scene type, visual character and conditions, and have diminishing increments. A configurable promotion window (`maxPromotionFraction`, default 25% of the item count) keeps the variety adjustment near the stronger remaining candidates; increase it to permit larger quality-rank tradeoffs. With no category evidence, variety preserves tournament order. Internal comparison points and variety utilities are not exposed as goodness scores.

Spending is displayed throughout creation: estimated cost from reported usage, a separate estimate for queued/planned work, and the total for the album project. `aiSpending` replaces the old hard-dollar `aiBudget`. By default an alarming confirmation appears at **$3, $4, $5, …**. Choose Continue to approve the next threshold, or Pause and exit to keep the checkpoint. Already approved thresholds are saved and are not repeated after restart. Warnings also account for estimated queued work, so a batch does not hide possible additional spending. They never impose an automatic dollar stop.

Reported input/output usage is priced using the configured model's Batch rates, including cached/cache-write details when available and configured long-context/billing multipliers. Default prices reflect [Luna Batch pricing](https://developers.openai.com/api/docs/models/gpt-6-luna) on 2026-11-28. Keep them current when models or provider prices change. Spending is an estimate, not a provider invoice; unknown usage remains separately pending. Normal creation avoids an extra image upload to count tokens in advance. Receipts are durable and replay-safe, including separately charged retry attempts. `project.json` retains the cumulative total; the operation's receipt ledger can reconstruct it after interruption without double-counting. Settings affecting an active process are checkpointed without credentials; the current API key is loaded when resuming.

Insufficient provider credits or account spending/usage limits show a dialog instead of failing the process, with three choices: **Continue after payment**, **Pause and exit**, or **Cancel creation…**. Continue retries after credits or provider limits are updated. Pause saves progress and exits; Cancel asks for confirmation before rollback. Only credit-rejected or unfinished requests are retried; completed results remain saved. HTTP 429 rate limits are not automatically treated as credit exhaustion.

Invalid or incomplete AI responses are retried silently, including malformed output and invalid photo descriptions or duplicate-group membership. `processing.maxInvalidResponseRetries` defaults to five retries after the initial response, per request. Only rejected requests are resubmitted; valid results are reused and retry usage is included in spending. Retry counts stay in memory and reset after restart. Once the allowance is exhausted, an error is shown and progress remains available for Resume. Other unexpected failures also retain saved progress. SDK transport retries are disabled; retrying an ambiguous submission requires recovery rather than blindly creating another paid job.

Results in all phases are matched by stable request ID rather than arrival order and checked for missing/duplicate responses, refusals, provider errors and invalid output. Group results reject unknown/repeated member IDs, overlapping groups and representatives outside their groups. Image partitions account for every input exactly once; member validation excludes its reference anchor. Each photo receives an `id` such as `picture-0`, tied to its sorted import index; final manifest order follows that index. Older unfinished checkpoints retain their original index order when imported so existing results keep the correct identities. Phase algorithms use deterministic ordering/seeds so checkpoint replay does not create new random requests. The project is marked complete only after the manifest is committed. Process data and known remote files are removed on completion or confirmed Cancel, and retained on Pause or unexpected failure.

The manifest has this shape:

```json
{
  "pictures": [
    {
      "id": "picture-0",
      "imageId": "0000",
      "originalPath": "img/img_202611281715000000.jpg",
      "title": "Cyclist on a winding path in evening light",
      "description": "A lone cyclist in a red jacket rides away from the camera in the lower right third of a wide outdoor view. The light gray path enters at the bottom center, bends right beneath the bicycle, and curves back toward the center in the middle distance. Dark trees line both sides, with overhanging branches framing a patch of pale yellow sky above the distant bend. Viewed from behind at roughly the rider's height, the bicycle and rider appear small against the surrounding trees. Warm light catches the jacket and the right edge of the path, while the foliage on the left remains in deep shadow.",
      "interestingDetails": "",
      "photographyAnalysis": "The curve leads the eye toward the subject. Soft side light separates the cyclist from the darker trees while retaining highlight detail.",
      "relativeRotation": 0,
      "originalRotation": 90,
      "originalMirrored": false,
      "location": { "latitude": 35.5, "longitude": 138.75 },
      "timestamp": "2026-11-28T17:15:00+09:00",
      "dimensions": {
        "mainSubject": ["A cyclist"],
        "sceneType": [],
        "visualCharacter": [],
        "conditions": []
      },
      "categoryIds": {
        "mainSubject": ["category-mainSubject-0-0-0"],
        "sceneType": [],
        "visualCharacter": [],
        "conditions": []
      }
    }
  ],
  "duplicateCandidateGroups": [],
  "duplicateDiscoveryStatus": "complete",
  "duplicateVerification": {
    "status": "complete",
    "groups": [],
    "singletonPictureIds": [],
    "unresolvedPictureIds": [],
    "stopReason": null
  },
  "bestPictureSelection": {
    "status": "complete",
    "groups": []
  },
  "categoryNormalization": {
    "status": "complete",
    "stopReason": null,
    "categories": [{"id":"category-mainSubject-0-0-0","dimension":"mainSubject","label":"Cyclist","definition":"A person riding a bicycle."}]
  },
  "globalRanking": {
    "status": "complete",
    "rounds": 0,
    "stopReason": "fewerThanTwoItems",
    "items": [{"id":"single-picture-0","pictureId":"picture-0","pictureIds":["picture-0"],"tournamentRank":0,"varietyRank":0}]
  },
  "aiSpending": {
    "estimatedSpentUsd": 0.000075,
    "pendingEstimateUsd": 0,
    "projectTotalUsd": 0.000075
  }
}
```

For an album with candidate duplicates, each `duplicateCandidateGroups` entry contains `pictureIds` referring to the original manifest items, a `representativePictureId` drawn from those members, and a `description` of their shared scene and composition. All original picture entries remain in `pictures`, including grouped pictures and singletons.

`duplicateVerification.groups` contains image-checked groups with member and representative IDs. Every candidate picture belongs to one checked group, `singletonPictureIds`, or `unresolvedPictureIds`; photos outside candidate groups are not sent for image verification. Verification status is `complete`, `request_limit`, `image_limit`, or `iteration_limit`. Unresolved images can remain after scheduled work completes. The example's spending value is illustrative; actual estimates depend on reported usage and configured prices.

`bestPictureSelection.groups` contains one `{ "pictureIds": ["picture-0", "picture-1"], "bestPictureId": "picture-1" }` entry per verified duplicate group. A winner is recorded only after every group member has been compared. An empty verified-group list completes selection without AI calls.

The import list and gallery support thousands of entries with virtualization and reusable rows. Previews use bounded, session-only memory caches: encoded thumbnails (16 MiB) and decoded bitmaps (32 MiB). Two workers generate previews up to 128 pixels for the import list and 384 pixels for the gallery, applying EXIF orientation and the recorded AI correction where available. New loading pauses during fast scrolling; decoded cached images remain available immediately. The viewer decodes a native reduced size covering its physical fitted viewport, then temporarily loads full resolution while zoomed, retaining the same geometry. Full-resolution images are released on fit, navigation, resize or close. The duplicate strip is horizontally virtualized, including for very large groups.

Duplicate discovery includes normalized category labels alongside each original representative description, timestamp and coordinates. A group's context always belongs to that representative; shared categories support matching but never override composition or weather/time-of-day distinctions.

Tests use generated images and temporary directories, including headless Avalonia tests for 3,000-item virtualization, row reuse, scroll-aware loading, resource ownership, selection/removal, and album creation. **All AI tests use mocked analyzers/clients or an in-memory SDK transport with a synthetic key and mock model. They never load application credentials or contact a real model.** Tests also cover incremental report writing, unordered/missing/duplicate Batch responses, provider failures, cancellation, early-consumer cleanup, metadata removal, every EXIF orientation, capture timestamps with known and unknown offsets, GPS hemispheres and invalid metadata, and matching capture context to unordered results. Duplicate-discovery tests cover all batching orders, configurable limits, strict reduction thresholds, global progress and consecutive stopping, original representative preservation, group validation, 3,000-picture batching, and atomic album creation across all phases.

Image-verification tests include a 3000-picture mixed group, regrouping rejected members, limits during proposed merges, exact membership accounting, smaller normalized images and unresolved states. Import tests cover sorting and timestamp precedence, collision counters, compound extensions, byte and modification-time preservation, copy-stage pause/resume and cancellation, prefix validation, and finishing the full AI pipeline after deleting originals. Process tests cover durable pause/restart, reused pending jobs, interrupted submissions, selective retries, quota recovery, spending thresholds and replay-safe accounting, checkpoint fallback, changed album copies and ownership-checked rollback. Headless UI tests exercise Pause/exit, closing a running window, Resume, and confirmation for both ordinary and credit-dialog cancellation on shared desktop/single-view hosts.

AI presentation tests inspect actual provider uploads for opaque IDs and shuffled request/item order, verify pixel/label/context pairing and validation-anchor placement, exercise reverse mappings for all membership fields, reject guessed internal IDs, and check presentation reuse after restart, cancellation cleanup, independent project aliases and older submitted jobs.

Best-picture tests cover the bounded 3,000-picture tournament, winner carryover, 512px orientation-corrected images with their helper reports, strict winner-only output, selective retries with spending accounting, and mid-wave pause/resume without repeating paid requests.

Dimension/ranking tests cover 3,000 short values in one normalization request, cross-batch reconciliation despite a low reduction ratio, overlapping categories, legacy text extraction and pending-job reuse, input/output/byte limits, a bounded 3,000-item ranking round, group-winner projection, diversity and quality protection, strict ordered outputs, selective retry spending, and interrupted waves/rounds resumed after the originals are deleted.

Gallery/viewer tests cover filename-ordered display IDs, category filtering, persistent group edits and interrupted-commit recovery, conflicting external edits, path validation, 3,000-photo row/strip virtualization, scroll-time badges, native reduced decoding, full-resolution swaps, zoom geometry, desktop clicks/swipes, touch taps, short swipes and multi-contact cancellation. They use a headless test application with generated photos; they do not launch Albuminator.

Development agents must follow and maintain [AGENTS.md](./AGENTS.md).
