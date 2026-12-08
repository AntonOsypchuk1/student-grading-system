# Experimental GNS3 diagram evidence extraction

This follow-up builds on local Tesseract OCR. It is an optional, offline
recognizer for screenshots of the GNS3 topology canvas, not a general-purpose
diagram parser or an assessment of network correctness. No grading model is
called during preparation.

## Usage

Restore the solution normally. The managed OpenCvSharp4 package and its Windows
x64/Linux x64 slim native runtimes are centrally versioned in
`Directory.Packages.props` (4.13.0.20260627). They provide core image-processing
functions without GUI or DNN modules. Windows requires the matching VC++
Redistributable if needed. Linux uses the portable x64 runtime; the existing
Tesseract native library and traineddata setup still applies. Unsupported
platforms can disable diagram recognition. This introduces no Python worker,
network calls, API keys or per-image cost.

In `SGS.Experiments/appsettings.json`:

```json
{
  "Experiment": {
    "PreparedPath": "experiments/prepared/routeros-pilot-diagrams-v1.json",
    "EnableDiagramRecognition": true,
    "Ocr": {
      "PageSegmentationMode": 6,
      "ImageScaleFactor": 2,
      "ConvertToGrayscale": false,
      "FallbackToSparseText": true
    }
  }
}
```

Keep the existing traineddata/path/language settings. Run `dotnet run --project
SGS.Experiments -- prepare` from the repository root. The new prepared path
preserves previous snapshots. Override `Experiment__EnableDiagramRecognition=false`
to compare the OCR-only profile; `Experiment__Ocr__FallbackToSparseText=false`
disables the fallback. Use a distinct prepared path for each configuration.
The API integration is opt-in via `DocumentDiagramRecognition:Enabled` (false
by default). Text-only processing never invokes the OCR or diagram recognizers.

## Algorithm (gns3-straight-links-v1)

1. Whole-image OCR first uses the configured primary profile. If no text is
   returned, optionally retry the original image with PSM 11. Never append or
   combine a failed primary reading with a second reading. Record whether a
   fallback was attempted and recovered text.
2. The diagram recognizer considers small raster PNG/JPEG images with a mostly
   uniform light canvas and at least two green interface badges. It is not
   conditional on OCR failure: readable labels alone do not establish edges.
3. Segment non-background pixels. Morphological opening removes thin strokes;
   closing groups icon interiors. Filter contours by the supported icon sizes.
4. For each icon pair, sample the straight corridor between their centers in
   a dilated dark-pixel mask. Ignore endpoint icon bounds and green badge
   regions; reject lines crossing a third icon. Require at least 15 visible
   samples and 85% coverage. Retain only connected candidates (2–24 nodes).
5. Read spatial label crops above each icon with Tesseract PSM 7. Aligned
   text-sized connected components tighten the crop, with a bounded second
   attempt for uncertain labels. Record the observed OCR label and confidence;
   never correct labels against an assignment rubric. Icon size/aspect gives
   a tentative shape category, not a verified device type.
6. Serialize an undirected graph with original-image node bounds, raw labels,
   OCR confidence and edge line coverage. Add a separate `diagram-img-...`
   canonical source with Mermaid text; retain `ocr-img-...` sources, native
   offsets and partial-extraction status. The Mermaid output contains an
   explicit warning and flags low-confidence labels. No graph is emitted when
   the recognition gates fail. Keep original image/page/section provenance.

The prepared JSON stores the structured graph in `sources[].diagram` and its
textual representation in `sources[].text` and the corresponding chunks/full
document. Subsequent grading runs record the frozen recognition profile. The
prepared case also stores `ocrSummary` with detected, recognized, no-text,
skipped, failed and fallback counts plus IDs of images without recognized text.

## Development verification

The four existing RouterOS lab PDFs contain five GNS3 topology screenshots
(lab3 and lab4 share a topology). Geometry regression tests inspect every
embedded image and compare exact edge pairs with the manually checked topology.

| Lab | Graph occurrences | Nodes | Visible undirected edges |
| --- | ---: | ---: | ---: |
| 1 | 2 | 5 | 3 |
| 2 | 1 | 7 | 6 |
| 3 | 1 | 12 | 11 |
| 4 | 1 | 12 | 11 |
| Total | 5 | 36 | 31 |

The geometry tests use a stub for the OCR label reader to isolate the geometry
algorithm; a full offline preparation also runs actual native Tesseract and
OpenCV on all four documents. On Debian x64 this produced all five graphs,
all 31 expected edges, 101 ordinary OCR sources and 167 combined chunks,
with zero OCR/diagram failure warnings. The separate blank-image fallback test
confirmed that an empty primary result attempts PSM 11 without fabricating
text (the Linux pilot's primary pass did not return any empty images).

Manually transcribed node labels matched exactly, ignoring case, in 16/36
occurrences; 34/36 had nonempty labels. The initial wider label crops matched
only 6/36 (25/36 nonempty). This is a useful improvement but not sufficient to
treat OCR labels as authoritative. Even a high-confidence label can be wrong.
All 63 active service tests passed, two existing tests were skipped, and the
API project built successfully. Windows execution is not verified here.

These development-sample counts are not a held-out accuracy estimate.
Lab3/lab4 are not independent diagrams. Static reference schematics without
the GNS3 visual cues are intentionally not reconstructed by this profile.

## Limits and research boundary

This profile deliberately does not reconstruct arbitrary diagrams, diagrams
without recognizable GNS3 interface badges, non-straight connectors, ports or
arrow direction. Port labels may appear in the ordinary OCR text but are not
assigned to graph edges. Size thresholds depend on the screenshot style and
scale. A connected graph can still contain wrong/missing links on unseen inputs;
line coverage is not calibrated confidence. Labels can be missing or wrong,
and icon categories are hypotheses. A diagram supports only the observation
that a visible link is drawn, not that devices are configured or packets flow.
All image-bearing documents remain Partial, and the grader must treat absent
or uncertain evidence as a reason for review rather than automatically failing
the student. Semantic analysis of new diagram families is future work.
