# GUI review and validation

1. Identify the operations available before the change from the implementation and existing tests. For the operations the change could affect, determine which are retained, changed, or removed. Consider interactions beyond display and input, such as selection, keyboard navigation, and copy and paste, where relevant.
2. Select the important affected and new operations and verify them in the actual GUI when possible. For automated tests, check how much of the actual user interaction they exercise.
3. Report separately what was established by code inspection, automated tests, and actual GUI interaction, and identify what remains unverified.
4. Distinguish reproduced defects, concerns inferred from code, and matters requiring a product or specification decision.
