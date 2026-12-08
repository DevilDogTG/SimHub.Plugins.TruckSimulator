# ADR-0011: Update the plugin from its channel in the packages repository

**Date:** 2026-12-08
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0009 (where the page looks for updates; everything else stays)

## Context
ADR-0009 made the plugin page read this repository's releases through the GitHub API: `releases/latest` on the
Stable channel, `releases?per_page=30` on Pre-release. That API counts 60 requests an hour per IP address without
sign-in, and sends each check to `api.github.com`.

The DevDogs.TruckSimulator family now publishes its packages in one public, packages-only repository,
`DevilDogTG/Packages.DevDogs.TruckSimulator`. Each product has `products/<package id>/channel.json` (schema 1: a
`stable` and a `beta` entry, each with version, tag, download address, size, SHA-256 and release page; format in
that repository's `CHANNELS.md`). Navigation Dash updates itself from its file, and this plugin's Navigation Dash
install card reads that file too (ADR-0010, `AddOns/PackageChannel`). This plugin's own file has existed since
1.10.0 was published there (package id `trucksimulator`).

## Options Considered

### Option A: keep the GitHub API of this repository
- **Pros:** nothing to change.
- **Cons:** two update sources in one family; the API's rate limit; release notes for players live next to the code.

### Option B: the channel file, with the GitHub API as a fallback
- **Cons:** two sources to keep in step, and a fallback that hides a broken channel.

### Option C: the channel file only
- **Pros:** one source for the family, one request per check on both channels, no API rate limit
  (`raw.githubusercontent.com`, cached for up to about five minutes), and the same reader as the install card.
- **Cons:** each release must update the file, in order (release, re-download and hash, then the file).

## Decision
Option C.
- **Source:** `https://raw.githubusercontent.com/DevilDogTG/Packages.DevDogs.TruckSimulator/main/products/trucksimulator/channel.json`,
  read by `PackageChannel` (a newer `schema` or another `product` fails the check).
- **Channels** (ADR-0009's semantics, now from the file): Stable offers the `stable` entry unless its version has a
  pre-release part; Pre-release offers the higher of `stable` and `beta`. Neither goes back: only a version above the
  running one is offered.
- **Package:** the download address must be exactly
  `https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-vX.Y.Z/DevDogs.TruckSimulator-X.Y.Z.zip`
  for the offered version `X.Y.Z` (tag and file name), with the size (at most 10 MB) and SHA-256 the file gives; the
  download must match both. Otherwise the notice says why and links the release page (`notes`, accepted only in the
  packages repository) for a manual install. The allow-list, the swap with rollback, the cleanup and the restart are
  ADR-0009's, unchanged.
- **A missing file** (404) fails the check ("the update channel was not found") instead of reporting "up to date":
  the file exists from 1.10.0 on, so a 404 means something is wrong. So does an entry the channel uses that is in the
  file without a usable version (a typo such as `"1.11"`): Stable checks `stable`, Pre-release both.
- **Release page:** the entry's `notes` when it points into the packages repository, otherwise that repository's
  release page for the version's tag, so a notice that says "download it from the release page" always has a link.
- **No GitHub API call is left** in the plugin (`GitHubReleases` is gone; `Updates/PluginReleases` turns a channel
  entry into the release the page shows).

## Consequences
**Easier:** one update source for every DevDogs plugin; no API rate limit; player-facing notes in one place.
**Harder:** releasing must update `channel.json` after the release is checked. Installed 1.6.0 to 1.10.0 still read
this repository's GitHub releases, so releases and pre-releases keep being published in both repositories (this
repository is public); from 1.11.0 on a dev build reaches testers only through the `beta` entry. The checksum still
proves an undamaged download, not who made it (ADR-0009; signing stays a separate decision).
