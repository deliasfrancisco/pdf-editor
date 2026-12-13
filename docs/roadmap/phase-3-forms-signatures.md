# Phase 3 - Forms and signatures (v0.2)

## Scope

- Fill AcroForms: text, checkbox, radio, dropdown. Flatten.
- Visual signature: draw, type or image.
- Digital signature: X.509 / PAdES via .NET crypto. Validate existing signatures.

## Notes

- Reuse the Phase 2 model: each form/signature action is an `IPdfEditor` bytes -> bytes operation recorded in `WorkingDocument`.
- Digital signing must be the last step before save (any later edit invalidates it); warn the user.
- Open question from the roadmap: are certificate signatures needed, or only drawn/image? Confirm with Diego before starting the digital part.

## Done when

- Forms in corpus PDFs fill, save and reopen with values intact; flatten removes fields.
- Signed PDF validates in the app and in Adobe Reader.
- Tests cover each field type, flatten, sign and validate.
