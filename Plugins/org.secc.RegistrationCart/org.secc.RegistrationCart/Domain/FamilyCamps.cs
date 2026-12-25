// <copyright>
// Copyright Southeast Christian Church
//
// Licensed under the  Southeast Christian Church License (the "License");
// you may not use this file except in compliance with the License.
// A copy of the License should be included with this file.
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using org.secc.RegistrationCart.Domain.Entities;
using org.secc.RegistrationCart.Domain.Pricing;

namespace org.secc.RegistrationCart.Domain;

/// <summary>One open option of a camp, with what decides who it is for.</summary>
/// <param name="CampusIds">The campuses the option is for; empty = every campus.</param>
/// <param name="CanRegister">It has a seat, or a wait list to join.</param>
public record CampChoice( string CampKey, int InstanceId, GradeBand Bands, int? MinAge, int? MaxAge, IReadOnlyList<int> CampusIds, bool CanRegister );

/// <summary>
/// A camp a family member could still be registered for. <see cref="Option"/> is set when there
/// is exactly one option for them, so a link can go straight to its form; otherwise the family
/// chooses on the camp's page, at <see cref="CampusId"/> when one campus is known.
/// </summary>
public record CampSuggestion( string CampKey, CampChoice? Option, int? CampusId );

/// <summary>
/// Which camps a family member who isn't going anywhere yet could be registered for, so the
/// cart can link each remaining child to their camp.
/// </summary>
public static class FamilyCamps
{
    private static readonly EligibilityService Eligibility = new EligibilityService();

    /// <summary>
    /// May this person register for the option, whatever its campus? The grade band decides
    /// (<see cref="EligibilityService"/>); an age the camp's name gives ("Under 18") only narrows
    /// the choice when the person's age is on file, as on the catalog page.
    /// </summary>
    public static bool IsFor( CampChoice option, GradeBand band, int? age ) =>
        Eligibility.IsVariantEligible( new OfferingVariant { EligibleGradeBands = option.Bands }, band )
        && ( age == null
            || ( ( option.MinAge == null || age >= option.MinAge ) && ( option.MaxAge == null || age <= option.MaxAge ) ) );

    /// <summary>
    /// The camps with something this person can register for, in the options' order.
    /// </summary>
    /// <param name="campusIds">
    /// The campuses the family is using (the ones in their cart, else their own). A camp with one
    /// option for the person there links straight to it; with none there, or several, the family
    /// chooses on the camp's page.
    /// </param>
    public static List<CampSuggestion> Suggest( IEnumerable<CampChoice> options, GradeBand band, int? age, IReadOnlyCollection<int> campusIds )
    {
        var suggestions = new List<CampSuggestion>();
        foreach ( var camp in options.Where( o => o.CanRegister && IsFor( o, band, age ) ).GroupBy( o => o.CampKey ) )
        {
            var open = camp.GroupBy( o => o.InstanceId ).Select( g => g.First() ).ToList();
            var here = open.Where( o => o.CampusIds.Count == 0 || o.CampusIds.Any( campusIds.Contains ) ).ToList();

            // With no campus to go by, a camp's only option is still theirs.
            var choices = campusIds.Count == 0 ? open : here;
            suggestions.Add( choices.Count == 1
                ? new CampSuggestion( camp.Key, choices[0], null )
                : new CampSuggestion( camp.Key, null, campusIds.Count == 1 && here.Any() ? campusIds.First() : ( int? ) null ) );
        }

        return suggestions;
    }

    /// <summary>
    /// Whether a registration the family made earlier is one they still have: its template is
    /// on the catalog now, or it is a camp of a season the catalog is offering. A camp whose
    /// registration window has closed leaves the catalog, but the child is still going to it.
    /// </summary>
    /// <param name="year">The season in the registration's camp name (empty when it isn't a camp).</param>
    /// <param name="openYears">The seasons of the camps on the catalog now.</param>
    public static bool IsCurrent( bool templateIsOpen, string? year, IReadOnlyCollection<string> openYears ) =>
        templateIsOpen || ( !string.IsNullOrEmpty( year ) && openYears.Contains( year ) );
}

/// <summary>
/// The people a family chose together on a camp's page, each with their option, carried from
/// one offering page to the next in the "Next" page parameter ("12.345,13.346": person alias
/// id, then registration instance id) so each one's questions follow the last.
/// </summary>
public static class RegistrationQueue
{
    /// <summary>More than a family would choose at once; the rest of a longer list is dropped.</summary>
    public const int MaxEntries = 20;

    public static List<(int PersonAliasId, int InstanceId)> Parse( string? text )
    {
        var queue = new List<(int PersonAliasId, int InstanceId)>();
        foreach ( var entry in ( text ?? "" ).Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries ) )
        {
            var parts = entry.Split( '.' );
            if ( parts.Length == 2
                && int.TryParse( parts[0], out var personAliasId ) && personAliasId > 0
                && int.TryParse( parts[1], out var instanceId ) && instanceId > 0
                && !queue.Contains( (personAliasId, instanceId) ) )
            {
                queue.Add( (personAliasId, instanceId) );
                if ( queue.Count == MaxEntries )
                {
                    break;
                }
            }
        }

        return queue;
    }

    public static string Format( IEnumerable<(int PersonAliasId, int InstanceId)> queue ) =>
        string.Join( ",", queue.Select( q => $"{q.PersonAliasId}.{q.InstanceId}" ) );

    /// <summary>
    /// What "Next" holds on the last person's page: no one follows, but the page is still one of
    /// the list, so its camper is kept if the family adds someone else there.
    /// </summary>
    public const string End = "0";

    /// <summary>
    /// The people to go on to from a page of the list, in order; null when the page isn't one
    /// of a list (no "Next"), so a page opened for one person behaves as it always has.
    /// </summary>
    /// <param name="pagePersonAliasId">The person the page was opened for ("Person").</param>
    /// <param name="pageInstanceId">The option the page was opened for ("Option").</param>
    /// <param name="addedPersonAliasId">
    /// The person just added, if any. When that isn't the page's person, the page's person goes
    /// to the front so their turn isn't lost.
    /// </param>
    public static List<(int PersonAliasId, int InstanceId)>? After( string? next, int? pagePersonAliasId, int? pageInstanceId, int? addedPersonAliasId )
    {
        if ( string.IsNullOrWhiteSpace( next ) )
        {
            return null;
        }

        var queue = Parse( next );
        if ( addedPersonAliasId.HasValue && pagePersonAliasId > 0 && pageInstanceId > 0 && pagePersonAliasId != addedPersonAliasId )
        {
            var page = (pagePersonAliasId.Value, pageInstanceId.Value);
            queue.Remove( page );
            queue.Insert( 0, page );
        }

        return queue;
    }

    /// <summary>
    /// The entries of a list that can still be registered, each under the person's current
    /// alias. The list comes from page parameters, which anyone can write, so only the family's
    /// own people stay; so do only options open on the catalog, and people not already in the
    /// cart for that option.
    /// </summary>
    /// <param name="personIdByAlias">The person each alias in the list belongs to (an alias that doesn't exist is absent).</param>
    /// <param name="familyAliasByPerson">The family's people, by person id, with the alias their pages use.</param>
    /// <param name="inCart">The cart's lines, by person id.</param>
    public static List<(int PersonAliasId, int InstanceId)> Remaining(
        IEnumerable<(int PersonAliasId, int InstanceId)> queue,
        IReadOnlyDictionary<int, int> personIdByAlias,
        IReadOnlyDictionary<int, int> familyAliasByPerson,
        ICollection<int> openInstanceIds,
        ICollection<(int PersonId, int InstanceId)> inCart )
    {
        var left = new List<(int PersonAliasId, int InstanceId)>();
        foreach ( var entry in queue )
        {
            if ( personIdByAlias.TryGetValue( entry.PersonAliasId, out var personId )
                && familyAliasByPerson.TryGetValue( personId, out var aliasId )
                && openInstanceIds.Contains( entry.InstanceId )
                && !inCart.Contains( (personId, entry.InstanceId) )
                && !left.Contains( (aliasId, entry.InstanceId) ) )
            {
                left.Add( (aliasId, entry.InstanceId) );
            }
        }

        return left;
    }
}
