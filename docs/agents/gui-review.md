# GUI review and validation

1. Identify the operations available before the change from the implementation and existing tests. For the operations the change could affect, determine which are retained, changed, or removed. Consider interactions beyond display and input, such as selection, keyboard navigation, and copy and paste, where relevant.
2. Select the important affected and new operations and verify them in the actual GUI when possible. For automated tests, check how much of the actual user interaction they exercise.
   To drive the running app, start from the FlaUI helpers in `tests/MSDIAL5/MsdialGuiAppUiTests/Infrastructure` (`MsdialSession` finds owned and modal windows and takes screenshots). Those tests do not build `MSDIAL.exe`; see "Writing tests" in that folder's README.
   Use WPF tests for bindings and state transitions. For actual clicks and keyboard input, use FlaUI and assert UI Automation properties such as selection, toggle state, visibility and bounds. Read only the relevant controls or subtree. Keep failure captures for diagnosis. Inspect images only for visual questions such as contrast or clipping, or when the control data cannot explain a failure.
   Drive every new control's own interaction at least once: drag a splitter, resize, scroll, tab through it. When a window takes keys before its controls (`PreviewKeyDown`), press each of them with the focus on a button, a text box and a list.
3. Report separately what was established by code inspection, automated tests, and actual GUI interaction, and identify what remains unverified.
4. Distinguish reproduced defects, concerns inferred from code, and matters requiring a product or specification decision.

When reviewing a new public property on a WPF view or control, identify its intended caller or
binding outside that view, such as a parent view's XAML binding. For behavior specific to the view,
check whether an existing notification is sufficient.

When reviewing analysis parameter import/export or adduct selection, also use
`docs/agents/parameter-files.md` to check saved selection and dataset-specific references.
