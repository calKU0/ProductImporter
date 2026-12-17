# lib

`ProductImporter.App` references `cdn_api20231.net.dll` – the .NET wrapper of the Comarch ERP XL API.
It is proprietary, ships with the Comarch ERP XL client / SDK and is **not** included in this repository.

To build the application, copy `cdn_api20231.net.dll` from your Comarch ERP XL installation into this folder.
The `ProductImporter.Core` library and the unit tests build without it.
