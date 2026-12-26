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
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.ViewModels;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// The family as the cart page shows it once something is in the cart: who is in the cart or
    /// registered, who isn't yet, and for each of those the camp they could be registered for
    /// with a link straight to it (<see cref="FamilyCamps"/>), so a family doesn't go back to
    /// the catalog and choose the campus and person again for each sibling.
    /// </summary>
    public class FamilyOverview
    {
        private readonly RockContext _rockContext;

        public FamilyOverview( RockContext rockContext )
        {
            _rockContext = rockContext;
        }

        /// <summary>An open camper option of the catalog, with what a link to it shows.</summary>
        private class Option
        {
            public CampChoice Choice { get; set; }
            public string Title { get; set; }
            public string RoleText { get; set; }
            public string TemplateIdKey { get; set; }
            public bool IsFull { get; set; }
        }

        /// <param name="self">The signed-in person, whose campus is used when the cart names none.</param>
        /// <param name="offeringUrl">The offering page of a template (IdKey) with a person (alias id) and option (instance id) chosen.</param>
        /// <param name="campUrl">The catalog's page for a camp (key) with a person (alias id) and, when known, a campus chosen.</param>
        public List<FamilyMemberBag> Build( CartManager manager, Person self, Model.Cart cart, Func<string, int, int, string> offeringUrl, Func<string, int, int?, string> campUrl )
        {
            var family = manager.GetRegisterablePeople().Where( p => p.PrimaryAliasId.HasValue ).ToList();
            var campuses = CampusCache.All().Select( c => new CampusName( c.Id, c.Name, c.ShortCode ) ).ToList();
            // What the catalog lists, without its fees and prices: nothing here shows them.
            var catalog = new CatalogService( _rockContext ) { ViewerCart = cart }.GetOptions();

            // Camper registrations named like a camp: what a remaining family member is offered.
            // Leader and ops-team registrations, and templates that aren't camps, are left to the catalog.
            var options = new List<Option>();
            foreach ( var i in catalog )
            {
                var name = CampNames.Parse( i.TemplateName, i.InstanceName, campuses );
                if ( name == null || name.IsServing )
                {
                    continue;
                }

                options.Add( new Option
                {
                    Choice = Choice( i, name ),
                    Title = name.Title,
                    RoleText = name.RoleText,
                    TemplateIdKey = Rock.Utility.IdHasher.Instance.GetHash( i.TemplateId ),
                    IsFull = i.IsFull
                } );
            }

            var personIds = family.Select( p => p.Id ).ToList();
            // The campus a calendar event gives an option on the catalog; other options go by their name.
            var linkedCampusIds = catalog.ToDictionary( i => i.InstanceId, i => i.CampusId );
            var having = InCart( cart, linkedCampusIds, campuses, out var cartCampusIds );
            foreach ( var held in Pending( personIds, cart?.Id ?? 0, linkedCampusIds, campuses ).Concat( Registered( personIds, catalog, linkedCampusIds, campuses ) ) )
            {
                if ( !having.TryGetValue( held.Key, out var camps ) )
                {
                    having[held.Key] = camps = new List<FamilyCampBag>();
                }

                camps.AddRange( held.Value );
            }

            // The campus the family is registering at: the cart's, else their own.
            var campusIds = cartCampusIds.Any() ? cartCampusIds
                : self?.PrimaryCampusId != null ? new List<int> { self.PrimaryCampusId.Value }
                : new List<int>();

            var members = new List<FamilyMemberBag>();
            foreach ( var person in family )
            {
                var member = new FamilyMemberBag
                {
                    PersonAliasId = person.PrimaryAliasId.Value,
                    FullName = person.FullName,
                    Camps = having.TryGetValue( person.Id, out var has ) ? has : new List<FamilyCampBag>()
                };

                var band = GradeBands.ForPerson( person );
                member.HasNoGrade = band == GradeBand.None;
                if ( !member.Camps.Any() )
                {
                    foreach ( var suggestion in FamilyCamps.Suggest( options.Select( o => o.Choice ), band, person.Age, campusIds ) )
                    {
                        var option = suggestion.Option != null ? options.First( o => o.Choice.InstanceId == suggestion.Option.InstanceId ) : null;
                        var url = option != null
                            ? offeringUrl( option.TemplateIdKey, member.PersonAliasId, option.Choice.InstanceId )
                            : campUrl( suggestion.CampKey, member.PersonAliasId, suggestion.CampusId );
                        if ( url.IsNullOrWhiteSpace() )
                        {
                            continue;
                        }

                        member.Suggestions.Add( new FamilySuggestionBag
                        {
                            Title = options.First( o => o.Choice.CampKey == suggestion.CampKey ).Title,
                            DetailText = option != null
                                ? new[] { CampusText( option.Choice.CampusIds ) ?? "All campuses", option.RoleText }.Where( t => t.IsNotNullOrWhiteSpace() ).JoinStrings( " · " )
                                : suggestion.CampusId.HasValue ? $"{CampusCache.Get( suggestion.CampusId.Value )?.Name}: choose an option"
                                : options.Where( o => o.Choice.CampKey == suggestion.CampKey ).SelectMany( o => o.Choice.CampusIds ).Distinct().Count() > 1 ? "Choose a campus"
                                : "Choose an option",
                            Url = url,
                            IsWaitList = option?.IsFull ?? false
                        } );
                    }
                }

                // Adults with nothing to show (a parent paying for the children) are left out.
                if ( member.Camps.Any() || member.Suggestions.Any() || band != GradeBand.Adults )
                {
                    members.Add( member );
                }
            }

            return members;
        }

        /// <summary>
        /// A camper option of the catalog as <see cref="FamilyCamps"/> judges it: its campus is
        /// its calendar event's, else its name's, and it can be registered for while it has a
        /// seat or a wait list.
        /// </summary>
        internal static CampChoice Choice( CatalogService.CatalogOption option, CampName name ) =>
            new CampChoice( name.CampKey, option.InstanceId, option.Bands, name.MinAge, name.MaxAge, CampusIds( option.CampusId, name ), !option.IsFull || option.WaitListEnabled );

        /// <summary>A campus the linked calendar event names wins over the ones in the name; none = every campus.</summary>
        private static List<int> CampusIds( int? linkedCampusId, CampName name ) =>
            linkedCampusId.HasValue ? new List<int> { linkedCampusId.Value } : name?.CampusIds.ToList() ?? new List<int>();

        private static List<int> CampusIds( Dictionary<int, int?> linkedCampusIds, int instanceId, CampName name ) =>
            CampusIds( linkedCampusIds.TryGetValue( instanceId, out var linked ) ? linked : null, name );

        private static string CampusText( IEnumerable<int> campusIds )
        {
            var names = campusIds.Select( id => CampusCache.Get( id )?.Name ).Where( n => n != null ).ToList();
            return names.Any() ? names.JoinStrings( " / " ) : null;
        }

        /// <summary>The cart's lines by person id (a line keeps the alias it was added with, which a merge can retire).</summary>
        private Dictionary<int, List<FamilyCampBag>> InCart( Model.Cart cart, Dictionary<int, int?> linkedCampusIds, List<CampusName> campuses, out List<int> cartCampusIds )
        {
            var result = new Dictionary<int, List<FamilyCampBag>>();
            var found = cartCampusIds = new List<int>();
            var lines = cart?.LineItems.Where( l => l.CartRegistrant != null ).ToList() ?? new List<Model.CartLineItem>();
            if ( !lines.Any() )
            {
                return result;
            }

            var aliasIds = lines.Select( l => l.CartRegistrant.PersonAliasId ).Distinct().ToList();
            var personIds = new PersonAliasService( _rockContext ).Queryable().AsNoTracking()
                .Where( a => aliasIds.Contains( a.Id ) )
                .Select( a => new { a.Id, a.PersonId } )
                .ToList()
                .ToDictionary( a => a.Id, a => a.PersonId );
            foreach ( var line in lines )
            {
                if ( !personIds.TryGetValue( line.CartRegistrant.PersonAliasId, out var personId ) )
                {
                    continue;
                }

                var name = CampNames.Parse( line.RegistrationTemplate?.Name, line.RegistrationInstance?.Name, campuses );
                var campusIds = CampusIds( linkedCampusIds, line.RegistrationInstanceId, name );
                found.AddRange( campusIds.Where( id => !found.Contains( id ) ).ToList() );
                if ( !result.TryGetValue( personId, out var camps ) )
                {
                    result[personId] = camps = new List<FamilyCampBag>();
                }

                camps.Add( new FamilyCampBag
                {
                    Title = name?.Title ?? line.RegistrationTemplate?.Name,
                    CampusName = CampusText( campusIds ),
                    IsInCart = true,
                    IsWaitList = line.IsWaitList
                } );
            }

            return result;
        }

        /// <summary>
        /// Family members on an earlier checkout whose payment hasn't been confirmed, by person
        /// id: they can't be registered for that option again until the office settles it
        /// (<see cref="CartManager.DuplicateRegistration"/>), so they aren't offered a camp.
        /// </summary>
        private Dictionary<int, List<FamilyCampBag>> Pending( List<int> personIds, int cartId, Dictionary<int, int?> linkedCampusIds, List<CampusName> campuses )
        {
            if ( !personIds.Any() )
            {
                return new Dictionary<int, List<FamilyCampBag>>();
            }

            return new Model.CartLineItemService( _rockContext ).Queryable().AsNoTracking()
                .Where( l => l.CartId != cartId
                    && personIds.Contains( l.CartRegistrant.PersonAlias.PersonId )
                    && ( l.Cart.Status == CartStatus.Processing
                        || ( l.Cart.Status == CartStatus.CheckedOut && l.Cart.ResolvedDateTime == null && l.Cart.LastCheckoutError != null ) ) )
                .Select( l => new
                {
                    l.CartRegistrant.PersonAlias.PersonId,
                    l.Cart.Status,
                    l.Cart.LastCheckoutError,
                    InstanceId = l.RegistrationInstanceId,
                    InstanceName = l.RegistrationInstance.Name,
                    TemplateName = l.RegistrationTemplate.Name
                } )
                .ToList()
                .Where( l => CheckoutRules.IsPendingCheckout( l.Status, l.LastCheckoutError, isResolved: false ) )
                .GroupBy( l => l.PersonId )
                .ToDictionary( g => g.Key, g => g
                    .Select( l =>
                    {
                        var name = CampNames.Parse( l.TemplateName, l.InstanceName, campuses );
                        return new FamilyCampBag
                        {
                            Title = name?.Title ?? l.TemplateName,
                            CampusName = CampusText( CampusIds( linkedCampusIds, l.InstanceId, name ) ),
                            IsPaymentPending = true
                        };
                    } )
                    .ToList() );
        }

        /// <summary>
        /// What the family is already registered for (wait list included), by person id: every
        /// instance of the templates on the catalog now, as on the catalog page, and the camps of
        /// the seasons it offers whose own registration has since closed
        /// (<see cref="FamilyCamps.IsCurrent"/>).
        /// </summary>
        private Dictionary<int, List<FamilyCampBag>> Registered( List<int> personIds, List<CatalogService.CatalogOption> catalog, Dictionary<int, int?> linkedCampusIds, List<CampusName> campuses )
        {
            if ( !personIds.Any() || !catalog.Any() )
            {
                return new Dictionary<int, List<FamilyCampBag>>();
            }

            // The templates the catalog shows, whether or not one is open for registration now.
            var settings = new Model.TemplateSettingService( _rockContext ).Queryable();
            var registrants = new RegistrationRegistrantService( _rockContext ).Queryable().AsNoTracking()
                .Where( r => !r.Registration.IsTemporary
                    && r.PersonAliasId.HasValue
                    && personIds.Contains( r.PersonAlias.PersonId )
                    && r.Registration.RegistrationInstance.RegistrationTemplate.IsActive );
            registrants = CartSettings.DefaultVisibility
                ? registrants.Where( r => !settings.Any( s => s.RegistrationTemplateId == r.Registration.RegistrationInstance.RegistrationTemplateId && !s.IsVisible ) )
                : registrants.Where( r => settings.Any( s => s.RegistrationTemplateId == r.Registration.RegistrationInstance.RegistrationTemplateId && s.IsVisible ) );

            var openTemplateIds = new HashSet<int>( catalog.Select( i => i.TemplateId ) );
            var openYears = catalog
                .Select( i => i.TemplateName )
                .Distinct()
                .Select( n => CampNames.Parse( n, null, campuses )?.Year )
                .Where( y => !string.IsNullOrEmpty( y ) )
                .Distinct()
                .ToList();

            return registrants
                .Select( r => new
                {
                    r.PersonAlias.PersonId,
                    InstanceId = r.Registration.RegistrationInstanceId,
                    InstanceName = r.Registration.RegistrationInstance.Name,
                    TemplateId = r.Registration.RegistrationInstance.RegistrationTemplateId,
                    TemplateName = r.Registration.RegistrationInstance.RegistrationTemplate.Name,
                    r.OnWaitList
                } )
                .ToList()
                .Where( r => FamilyCamps.IsCurrent( openTemplateIds.Contains( r.TemplateId ), CampNames.Parse( r.TemplateName, r.InstanceName, campuses )?.Year, openYears ) )
                .GroupBy( r => r.PersonId )
                .ToDictionary( g => g.Key, g => g
                    .GroupBy( r => r.InstanceId )
                    .Select( i =>
                    {
                        var row = i.First();
                        var name = CampNames.Parse( row.TemplateName, row.InstanceName, campuses );
                        return new FamilyCampBag
                        {
                            Title = name?.Title ?? row.TemplateName,
                            CampusName = CampusText( CampusIds( linkedCampusIds, row.InstanceId, name ) ),
                            IsWaitList = i.All( r => r.OnWaitList )
                        };
                    } )
                    .ToList() );
        }
    }
}
