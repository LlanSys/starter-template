# Product codes

Each product has a code: its namespace prefix and a number. The number is unique across all products and never reused, so products with the same initials still differ. The code starts every customer reference the product issues, for example `LP03-26-00042-73`.

| Code | Product |
| --- | --- |
| ST00 | StarterTemplate (never sold) |
| LE01 | LlanEd |
| LS02 | LlanSacco |
| LP03 | LlanPharm |

The next free number is **04**. Add a row here when you create a product, and pass the number to `scripts/rename-template.ps1 -ProductNumber`. Never change a product's code once it has customers.
