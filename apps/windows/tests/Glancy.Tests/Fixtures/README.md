# Permission samples

Two synthetic, one-page fixtures use the text “Glancy - Reading sample” and “Budget 72846”,
with a reference to standard Helvetica and no embedded fonts. They are for tests only.

The unprotected input is the output of `pdf("text")` in the project's
`apps/macos/Scripts/followup_fixtures.py`. The following code documents how to
regenerate the permissions using pypdf 7.4.2 with its crypto extra. Run it only
on the synthetic input in a fresh temporary folder. Encryption uses random salts,
so file hashes change on regeneration.

```python
from pypdf import PdfReader, PdfWriter
from pypdf.constants import UserAccessPermissions as P

for name, user in (("no-copy", ""), ("needs-password", "fixture-reader")):
    doc = PdfWriter()
    doc.add_page(PdfReader("text.pdf").pages[0])
    doc.add_metadata({"/Title": "Glancy permission test", "/Creator": "Glancy synthetic fixtures"})
    doc.encrypt(user, "fixture-owner", permissions_flag=P(0xFFFFFFFC) & ~P.EXTRACT &
                ~P.EXTRACT_TEXT_AND_GRAPHICS, algorithm="AES-256")
    doc.write(name + ".pdf")
```
