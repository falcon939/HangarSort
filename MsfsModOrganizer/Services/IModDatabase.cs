using System;
using System.Collections.Generic;
using MsfsModOrganizer.Models;
using Region = MsfsModOrganizer.Models.Region;

namespace MsfsModOrganizer.Services
{
    /// <summary>
    /// Defines the contract for accessing airport and geographical data within the mod database.
    /// </summary>
    public interface IModDatabase
    {
        /// <summary>
        /// Attempts to find an airport by its unique ICAO/IATA code.
        /// </summary>
        /// <param name="code">The airport code.</param>
        /// <returns>An <see cref="Airport"/> if found; otherwise, null.</returns>
        Airport? FindAirport(string code);

        /// <summary>
        /// Gets the full name of the country associated with the given airport code.
        /// </summary>
        /// <param name="code">The airport code.</param>
        /// <returns>The country name.</returns>
        string GetCountryName(string code);

        /// <summary>
        /// Gets the region name associated with the given airport code.
        /// </summary>
        /// <param name="code">The airport code.</param>
        /// <returns>The region name, or null if no region is assigned.</returns>
        string? GetRegionName(string code);

        /// <summary>
        /// Gets the continent name associated with the given airport code.
        /// </summary>
        /// <param name="code">The airport code.</param>
        /// <returns>The continent name.</returns>
        string GetContinentName(string code);

        /// <summary>
        /// Attempts to guess an airport based on a partial or malformed code.
        /// </summary>
        /// <param name="code">The string to evaluate.</param>
        /// <returns>An <see cref="Airport"/> if a match is guessed; otherwise, null.</returns>
        Airport? GuessAirportFromCode(string code);

        /// <summary>
        /// Gets the dictionary of loaded airports by ident.
        /// </summary>
        Dictionary<string, Airport> Airports { get; }

        /// <summary>
        /// Gets the dictionary of loaded countries by code.
        /// </summary>
        Dictionary<string, Country> Countries { get; }

        /// <summary>
        /// Gets the dictionary of loaded regions by code.
        /// </summary>
        Dictionary<string, Region> Regions { get; }
    }
}
