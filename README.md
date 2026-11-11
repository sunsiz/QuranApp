# Quran MAUI Blazor Hybrid Application

A comprehensive Quran study tool, designed for the Uzbek language, leveraging the power of .NET Multi-platform App UI (MAUI) and Blazor Hybrid technologies.

<a href="https://play.google.com/store/apps/details?id=org.suleymaniyevakfi.quron"><img src="https://developer.apple.com/assets/elements/badges/download-on-the-app-store.svg" alt="Download on the App Store" width="270" height="80"></a>

<a href="https://apps.apple.com/us/app/qur%CA%BCon-tafsiri/id6499478366"><img src="https://play.google.com/intl/en_us/badges/static/images/badges/en_badge_web_generic.png" alt="Download on the App Store" width="323" height="125"></a>


## Key Features

- **Uzbek Translation**: Offers a comprehensive Quran translation in Uzbek with Cyrillic and Latin scripts, presented alongside the original Arabic text.

- **Sura and Aya Listing**: Displays a detailed list of Suras and Ayas, each with its original Arabic text, translation, and additional comments.

- **Bookmarking**: Allows users to bookmark specific Ayas for future reference.

- **Note-Taking**: Enables users to take notes for each Aya, facilitating personal reflections and additional research.

- **Customizable Font Size**: Provides an option to adjust the font size for enhanced readability.

- **Language support**: Provides an option to use the app in Cyrillic or Latin scripts in the settings.

- **Search Functionality**: Includes a search feature for exploring Aya translations and comments.

- **Go to Aya**: Allows direct navigation to a specific Aya.

- **Resume Reading**: Marks the last reading position, enabling users to resume from where they left off.

- **Backup and restore**: Exports notes, favorites, collections (including their verses and metadata), and the explicitly saved reading position. Restore merges collections by name, keeps existing collection and membership metadata, updates matching notes, and replaces the reading position only when present in the backup. Older notes/favorites backups remain supported. Backup files are limited to 10 MB.

- **Sharing**: Facilitates sharing Ayas and notes with others.

- **Database Integration**: Integrates with an existing database for a rich, detailed, and accurate source of Quranic text, translations, and comments.

- **Content updates**: A store upgrade preserves the writable database. New app versions merge newer bundled Sura metadata and Aya translations into it; downloaded updates use the same transactional merge. Notes, favorites, collections, reading position, and Arabic verse text are preserved. A newer downloaded content version is never replaced by an older bundle.

## Update log

### Unreleased
* Merge newer bundled and downloaded content without replacing the user's database; validate content identifiers and persist the content version with the transaction.
* Improve update errors for both Uzbek scripts and reject incomplete or personal-data-containing publishing templates.
* Improve menu contrast in light and dark themes and load collection counts with a single grouped query.
* The currently released app requires a reachable hosted update file; these app-side improvements require a future release.

### Version 2.2 (2026-10-30)
* Migrated to .NET 10 and refreshed application dependencies.
* Updated Quran translation data and the bundled database; added database indexes for frequently queried data.
* Improved navigation accessibility, keyboard focus, responsive layouts, dark-mode styling, and safe-area handling.
* Added reusable loading and empty states, centralized error messages, and HTML-encoded search highlights.

### Version 2.1 (2025-11-20)
* Add options to show or hide Arabic text, Translations, Comments.
* Fixed virtualization caused sudden jumps while scrolling in AyaList.
* Improved UI and some features.

### Version 2.0 (2025-11-14)
* Add light/dark mode.
* Can auto update database.
* Import/export settings.
* İnstant language script and theme switching.
* Favorites feature improved and replaced by collections feature.
* Fixed some errors in content.
* improved UI and some features.

### Version 1.2 (2025-06-180)
* Fixed some errors in content.
* Add Latin script support alongside Cyrillic Uzbek scripts.

### Version 1.1 (2024-10-10)
* Fixed some errors in content.
* improved UI and some features.

### Version 1.0 (2024-04-27)
* First release


## Screenshots

### Phone Screenshots

![Home Page](ScreenShots/Screenshot_1713472935.png)

![Sura Listing](ScreenShots/Screenshot_1713472945.png)

![Aya Listing](ScreenShots/Screenshot_1713472999.png)

![Favorite Ayas](ScreenShots/Screenshot_1713473009.png)

![Notes](ScreenShots/Screenshot_1713473013.png)

![Settings](ScreenShots/Screenshot_1713473034.png)

![Search](ScreenShots/Screenshot_1713527643.png)

### Tablet Screenshots

![Home Page](ScreenShots/Screenshot_1713511293.png)

![Sura Listing](ScreenShots/Screenshot_1713511316.png)

![Aya Listing](ScreenShots/Screenshot_1713511360.png)

![Favorite Ayas](ScreenShots/Screenshot_1713511381.png)

![Notes](ScreenShots/Screenshot_1713511387.png)

![Settings](ScreenShots/Screenshot_1713511373.png)

![Search](ScreenShots/Screenshot_1713511429.png)

## Future Enhancements

- ~~**Note Existence Check**: To prevent duplication, the application will verify the existence of a note for a specific Aya before adding a new one.~~

- ~~**UI Optimization**: Future updates will focus on enhancing the user interface for a better user experience~~

## Potential Feature Ideas

- ~~**Database Update via Web API**: A potential feature could be the ability to update the database through the internet via a web API, allowing for real-time updates and additions to the Quranic text, translations, and comments.~~

## Contributing

Contributions from the community are welcome.

## License

This project is licensed under the terms of the GPL-3.0 license.
