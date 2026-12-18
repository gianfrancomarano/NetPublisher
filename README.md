# NetPublisher

## Synopsis
NetPublisher is a desktop application for .NET that centralizes project publication management in a single workflow. Built on .NET Framework 4.8 with a WPF user interface, it runs as a 64-bit executable and enforces a single running instance through a named mutex. Product code: NETPUBLISHER.

## Purpose
The solution helps teams and individual developers organize, review, and deliver publication artifacts without switching between disconnected tools. It combines repository browsing, file transfer, cleanup, and preference management inside one branded window.

## Core functions
- Project publication management through a unified flow.
- GitHub repository browsing and selection.
- FTP exploration and file operations via a dedicated explorer control.
- Detection and removal of orphaned publication assets.
- User preferences, including AI service configuration.
- Profile, preference, and connection persistence.
- Automatic update check tied to product code NETPUBLISHER.
- Single-instance execution with splash screen at startup.
- Themed WPF interface with Segoe UI typography and adaptive controls.

## Operational flows
1. Startup: the application launches a splash screen, verifies that no other instance is running, and opens the main window.
2. Main window: the user accesses publication profiles, connections, and workflow actions from the central shell.
3. GitHub flow: open the repositories window, list available repositories, and select the target for publication.
4. FTP flow: open the FTP explorer, navigate remote directories, and manage files through the operation status bar.
5. Cleanup flow: open the orphans window, review unreferenced assets, and remove them.
6. Preferences flow: configure the AI service and other application settings through the preferences dialog.
7. Exit: resources are released and the mutex is closed.

## Modules
- Main window: primary shell with title bar, brand accent, and navigation.
- GitHub repositories window: repository listing and selection.
- FTP explorer window and control: remote file browsing and transfer status.
- Orphans cleanup window: identification and deletion of orphaned items.
- Preferences window: settings tabs, including AI service options.
- Background services: workflow orchestration, profile store, preferences store, connection store, and update check.

## Publication
NetPublisher supports publishing to GitHub repositories and FTP endpoints. Publication artifacts are coordinated through the workflow service and tracked by profile and connection stores. No specific endpoints or credentials are included in this document.

## Commercial benefits
- Single point of control for project deliveries, reducing tool fragmentation.
- Support for both GitHub and FTP distribution channels in one license.
- Automated orphan cleanup lowers storage waste and deployment risk.
- Centralized preferences simplify onboarding and standardization across users.
- Update mechanism keeps the product current without manual intervention.
- Professional desktop experience optimized for 64-bit Windows environments.
