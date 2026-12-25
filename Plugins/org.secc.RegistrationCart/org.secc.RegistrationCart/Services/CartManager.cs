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
using System.Data;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;
using org.secc.RegistrationCart.Model;
using Rock;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Domain.Pricing;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// All cart mutations, scoped to one RockContext and one signed-in person. Every
    /// method re-validates ownership and eligibility server side; never trust the client.
    /// </summary>
    public class CartManager
    {
        private static readonly EligibilityService Eligibility = new EligibilityService();

        private readonly RockContext _rockContext;
        private readonly Person _person;

        public CartManager( RockContext rockContext, Person person )
        {
            _rockContext = rockContext ?? throw new ArgumentNullException( nameof( rockContext ) );
            _person = person ?? throw new ArgumentNullException( nameof( person ) );
        }

        #region Cart lookup

        /// <summary>The person's open cart with its full graph, or null.</summary>
        public Cart GetOpenCart()
        {
            return CartGraph( OpenCarts() ).FirstOrDefault();
        }

        /// <summary>
        /// The id of the person's open cart, or null. Loads no entities, so a checkout can claim
        /// the cart first and then read its contents fresh.
        /// </summary>
        public int? GetOpenCartId()
        {
            return OpenCarts().Select( c => ( int? ) c.Id ).FirstOrDefault();
        }

        private IQueryable<Cart> OpenCarts()
        {
            var aliasIds = AliasIds();
            return new CartService( _rockContext ).Queryable()
                .Where( c => c.Status == CartStatus.Open && aliasIds.Contains( c.OwnerPersonAliasId ) )
                .OrderByDescending( c => c.Id );
        }

        /// <summary>
        /// The person's checkouts that took, or may have taken, a payment without finishing
        /// (<see cref="CheckoutRules.IsPendingCheckout"/>), newest first. The pages warn the payer
        /// not to pay again until the office has checked.
        /// </summary>
        public List<Cart> GetPendingCheckouts()
        {
            var aliasIds = AliasIds();
            return PendingCheckouts.Candidates( new CartService( _rockContext ).Queryable().AsNoTracking() )
                .Where( c => aliasIds.Contains( c.OwnerPersonAliasId ) )
                .OrderByDescending( c => c.Id )
                .ToList()
                .Where( PendingCheckouts.IsPending )
                .ToList();
        }

        /// <summary>All the person's alias ids.</summary>
        private List<int> AliasIds()
        {
            // Query aliases explicitly: the current person may have been loaded by another
            // context, so its navigation collections can't be relied on.
            var aliasIds = new PersonAliasService( _rockContext ).Queryable()
                .Where( a => a.PersonId == _person.Id )
                .Select( a => a.Id )
                .ToList();
            if ( _person.PrimaryAliasId.HasValue && !aliasIds.Contains( _person.PrimaryAliasId.Value ) )
            {
                aliasIds.Add( _person.PrimaryAliasId.Value );
            }

            return aliasIds;
        }

        /// <summary>
        /// Why the camper can't be registered for the option again, or null: they're on a
        /// checkout whose payment hasn't been confirmed, or already registered for it (wait list
        /// included) while duplicate registrations are prevented (<see cref="CartSettings"/>).
        /// </summary>
        /// <param name="cartId">The cart asking, which doesn't count against itself.</param>
        public static string DuplicateRegistration( RockContext rockContext, int personId, int registrationInstanceId, string instanceName, string camperName, int cartId )
        {
            var pendingLines = new CartLineItemService( rockContext ).Queryable().AsNoTracking()
                .Where( l => l.RegistrationInstanceId == registrationInstanceId
                    && l.CartId != cartId
                    && l.CartRegistrant.PersonAlias.PersonId == personId
                    && ( l.Cart.Status == CartStatus.Processing
                        || ( l.Cart.Status == CartStatus.CheckedOut && l.Cart.ResolvedDateTime == null && l.Cart.LastCheckoutError != null ) ) )
                .Select( l => new { l.Cart.Status, l.Cart.LastCheckoutError, l.Cart.ResolvedDateTime } )
                .ToList();
            if ( pendingLines.Any( c => CheckoutRules.IsPendingCheckout( c.Status, c.LastCheckoutError, c.ResolvedDateTime.HasValue ) ) )
            {
                return $"{camperName} is on an earlier checkout for {instanceName} whose payment hasn't been confirmed. Please contact the office before registering them again.";
            }

            if ( CartSettings.PreventDuplicateRegistrations && new RegistrationRegistrantService( rockContext ).Queryable()
                .Any( r => r.Registration.RegistrationInstanceId == registrationInstanceId && !r.Registration.IsTemporary && r.PersonAlias.PersonId == personId ) )
            {
                return $"{camperName} is already registered for {instanceName}.";
            }

            return null;
        }

        public Cart GetOrCreateOpenCart()
        {
            var cart = GetOpenCart();
            if ( cart != null )
            {
                return cart;
            }

            if ( !_person.PrimaryAliasId.HasValue )
            {
                throw new InvalidOperationException( "The current person has no primary alias." );
            }

            cart = new Cart { OwnerPersonAliasId = _person.PrimaryAliasId.Value, Status = CartStatus.Open };
            new CartService( _rockContext ).Add( cart );
            _rockContext.SaveChanges();
            return GetOpenCart();
        }

        public static IQueryable<Cart> CartGraph( IQueryable<Cart> query ) =>
            query
                .Include( c => c.Registrants )
                .Include( c => c.LineItems.Select( l => l.CartRegistrant ) )
                .Include( c => c.LineItems.Select( l => l.RegistrationTemplate ) )
                .Include( c => c.LineItems.Select( l => l.RegistrationInstance ) )
                // Not the add-ons' fee items: one staff deleted would drop its add-on from the
                // join. Add-ons carry their snapshot name and price.
                .Include( c => c.LineItems.Select( l => l.AddOns ) );

        public PricedCart Price( Cart cart ) => CartPricing.Price( cart );

        #endregion

        #region Family

        /// <summary>People the current person may register: themselves plus family members.</summary>
        public List<Person> GetRegisterablePeople()
        {
            var people = new PersonService( _rockContext )
                .GetFamilyMembers( _person.Id, includeSelf: true )
                .Select( gm => gm.Person )
                .Where( p => !p.IsDeceased )
                .Distinct()
                .ToList();

            if ( !people.Any( p => p.Id == _person.Id ) )
            {
                people.Add( _person );
            }

            return people
                .OrderBy( p => p.Id == _person.Id ? 0 : 1 )
                .ThenBy( p => p.AgeClassification == AgeClassification.Adult ? 0 : 1 )
                .ThenBy( p => p.GradeOffset ?? int.MaxValue )
                .ThenBy( p => p.FirstName )
                .ToList();
        }

        /// <summary>Is <paramref name="personAliasId"/> the current person or one of their family?</summary>
        public Person ResolveRegisterablePerson( int personAliasId )
        {
            var person = new PersonAliasService( _rockContext ).GetPerson( personAliasId );
            if ( person == null )
            {
                return null;
            }

            return GetRegisterablePeople().Any( p => p.Id == person.Id ) ? person : null;
        }

        /// <summary>
        /// Creates a new child in the current person's family, with the birthdate and grade the
        /// parent gave. Refuses a name the family already has (so the same child can't be added
        /// twice and then registered twice) and more than <paramref name="maxPerDay"/> new people
        /// in a day. The record is Pending, with the template's connection status (else Prospect),
        /// as Rock's registration creates people. Returns the new person.
        /// </summary>
        /// <param name="gradeOffset">Rock's grade offset (years to graduation), or null when not in school yet.</param>
        /// <param name="template">The registration the child is being added for.</param>
        public Person AddChildToFamily( string firstName, string lastName, DateTime? birthDate, int? gradeOffset, RegistrationTemplate template, int maxPerDay, out string errorMessage )
        {
            errorMessage = null;
            firstName = ( firstName ?? "" ).Trim();
            lastName = ( lastName ?? "" ).Trim();
            if ( firstName.IsNullOrWhiteSpace() || lastName.IsNullOrWhiteSpace() )
            {
                errorMessage = "First and last name are required.";
                return null;
            }

            if ( birthDate == null || birthDate.Value.Date > RockDateTime.Today )
            {
                errorMessage = "Please enter the child's birthdate.";
                return null;
            }

            if ( gradeOffset.HasValue && !DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.SCHOOL_GRADES.AsGuid() ).DefinedValues.Any( v => v.Value.AsIntegerOrNull() == gradeOffset ) )
            {
                errorMessage = "Please choose a grade from the list.";
                return null;
            }

            var family = _person.GetFamily( _rockContext );
            if ( family == null )
            {
                errorMessage = "You are not in a family in Rock, so a child cannot be added.";
                return null;
            }

            var familyMembers = new GroupMemberService( _rockContext ).Queryable().AsNoTracking()
                .Where( m => m.GroupId == family.Id )
                .Select( m => new { m.Person.FirstName, m.Person.NickName, m.Person.LastName, m.Person.CreatedDateTime } )
                .ToList();
            if ( familyMembers.Any( m => SameName( m.LastName, lastName ) && ( SameName( m.FirstName, firstName ) || SameName( m.NickName, firstName ) ) ) )
            {
                errorMessage = $"{firstName} {lastName} is already in your family. Choose them from the list instead.";
                return null;
            }

            var since = RockDateTime.Now.AddDays( -1 );
            if ( maxPerDay > 0 && familyMembers.Count( m => m.CreatedDateTime >= since ) >= maxPerDay )
            {
                errorMessage = "No more people can be added to your family today. Please contact the office for help.";
                return null;
            }

            var childRole = GroupTypeCache.GetFamilyGroupType().Roles
                .FirstOrDefault( r => r.Guid == Rock.SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_CHILD.AsGuid() );
            if ( childRole == null )
            {
                errorMessage = "Rock's family child role could not be found.";
                return null;
            }

            var child = new Person
            {
                FirstName = firstName,
                LastName = lastName,
                RecordTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ),
                RecordStatusValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING.AsGuid() ),
                ConnectionStatusValueId = template?.ConnectionStatusValueId
                    ?? DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PROSPECT.AsGuid() ),
                IsEmailActive = true,
                Gender = Gender.Unknown
            };
            child.SetBirthDate( birthDate.Value.Date );
            if ( gradeOffset.HasValue )
            {
                child.GradeOffset = gradeOffset;
            }

            PersonService.AddPersonToFamily( child, true, family.Id, childRole.Id, _rockContext );
            _rockContext.SaveChanges();
            return child;
        }

        private static bool SameName( string a, string b ) =>
            a.IsNotNullOrWhiteSpace() && string.Equals( a.Trim(), b, StringComparison.OrdinalIgnoreCase );

        #endregion

        #region Line items

        /// <summary>What adding or changing a cart line came to.</summary>
        public class SaveLineResult
        {
            /// <summary>The saved line, or null when refused.</summary>
            public CartLineItem Line { get; set; }

            public string ErrorMessage { get; set; }

            /// <summary>Only a new signature is missing (the option or answers changed from what was signed).</summary>
            public bool NeedsSignature { get; set; }

            /// <summary>
            /// Where the line goes (wait list or seat), when that was worked out. The page shows the
            /// form for that placement, so a camper who just got a seat sees the questions
            /// wait-listed registrants skip.
            /// </summary>
            public bool? IsWaitList { get; set; }

            /// <summary>
            /// Fee items with a Maximum Usage, by fee item id: how many are left for the line now
            /// (0 = sold out for it), when that was worked out. A refusal carries it to the page,
            /// which may have loaded before an extra sold out: its sold-out marks and the number
            /// it asks the family to choose then follow the server's count.
            /// </summary>
            public Dictionary<int, int> FeeItemsRemaining { get; set; }

            /// <summary>
            /// Set when the family typed a code but the discount code workflow applied the line's
            /// code instead (financial assistance), as RegistrationEntry did: the line keeps the
            /// workflow's code.
            /// </summary>
            public string DiscountNotice { get; set; }
        }

        /// <summary>
        /// Adds a registrant-for-instance line with the chosen fee items, enforcing ownership,
        /// grade-band eligibility, uniqueness, capacity, Rock's fee rules and the template's form
        /// questions. Prices are snapshotted. The line takes at most one discount code (see
        /// <see cref="SaveLineItem"/>).
        /// </summary>
        public SaveLineResult AddLineItem( int personAliasId, int registrationInstanceId, IEnumerable<int> feeItemIds, Dictionary<Guid, object> fieldValues, string discountCode, string signatureData, Guid? discountCodeWorkflowGuid ) =>
            SaveLineItem( null, personAliasId, registrationInstanceId, feeItemIds, fieldValues, discountCode, signatureData, discountCodeWorkflowGuid, save: true );

        /// <summary>
        /// Changes a line in the open cart before checkout: its option (within the same template),
        /// fee items and form answers, under the same rules as adding it. The camper can't change.
        /// Unchanged choices keep their snapshot prices. The signature carries over only while the
        /// option and answers are the ones it was signed for; the discount code workflow runs again
        /// only when they changed.
        /// </summary>
        public SaveLineResult UpdateLineItem( int lineItemId, int personAliasId, int registrationInstanceId, IEnumerable<int> feeItemIds, Dictionary<Guid, object> fieldValues, string discountCode, string signatureData, Guid? discountCodeWorkflowGuid ) =>
            SaveLineItem( lineItemId, personAliasId, registrationInstanceId, feeItemIds, fieldValues, discountCode, signatureData, discountCodeWorkflowGuid, save: true );

        /// <summary>
        /// Everything adding or changing the line would check except the signature, without saving:
        /// the page asks before the family signs, so a signature isn't spent on answers the cart
        /// would refuse.
        /// </summary>
        public SaveLineResult CheckLineItem( int? lineItemId, int personAliasId, int registrationInstanceId, IEnumerable<int> feeItemIds, Dictionary<Guid, object> fieldValues, string discountCode ) =>
            SaveLineItem( lineItemId, personAliasId, registrationInstanceId, feeItemIds, fieldValues, discountCode, null, null, save: false );

        /// <summary>A line in the person's open cart, or null.</summary>
        public CartLineItem GetOpenLine( int lineItemId ) =>
            GetOpenCart()?.LineItems.FirstOrDefault( l => l.Id == lineItemId );

        /// <summary>
        /// Fee items with a Maximum Usage in Rock, by fee item id: how many are left for one line
        /// of the cart for the instance, after the cart's other lines for it (the line's own
        /// extras are not taken off). Zero or less means sold out for that line. The same count
        /// decides what a line may be saved with and what its edit page offers.
        /// </summary>
        /// <param name="lineId">The line, or 0 for one being added.</param>
        public Dictionary<int, int> FeeItemsLeftForLine( Cart cart, RegistrationInstance instance, int lineId )
        {
            var remaining = new FeeItemUsage( _rockContext ).Remaining( new[] { instance }, cart?.Id )[instance.Id];
            var otherLines = cart?.LineItems.Where( l => l.RegistrationInstanceId == instance.Id && l.Id != lineId ).ToList() ?? new List<CartLineItem>();
            return remaining.ToDictionary( r => r.Key, r => r.Value - otherLines.Sum( l => l.AddOns.Count( a => a.RegistrationTemplateFeeItemId == r.Key ) ) );
        }

        /// <summary>
        /// Adds, changes or (without <paramref name="save"/>) checks a line. Its discount code is
        /// one of its registration template's discounts, chosen the way SECC's RegistrationEntry
        /// chose a registration's code: the template's first automatic discount that can be used,
        /// else the discount code workflow's code (financial assistance), which locks the line's
        /// code; a code the family types replaces an automatic one. Each line has its own code;
        /// a shared code may be typed on several lines, and each use counts toward its
        /// Maximum Usage.
        /// </summary>
        private SaveLineResult SaveLineItem( int? lineItemId, int personAliasId, int registrationInstanceId, IEnumerable<int> feeItemIds, Dictionary<Guid, object> fieldValues, string discountCode, string signatureData, Guid? discountCodeWorkflowGuid, bool save )
        {
            var result = new SaveLineResult();
            Cart cart;
            CartLineItem existing = null;
            if ( lineItemId.HasValue )
            {
                cart = GetOpenCart();
                existing = cart?.LineItems.FirstOrDefault( l => l.Id == lineItemId.Value );
                if ( existing == null )
                {
                    return Refuse( result, "That registration is no longer in your cart." );
                }
            }
            else
            {
                cart = save ? GetOrCreateOpenCart() : GetOpenCart();
            }

            var registrantPerson = ResolveRegisterablePerson( personAliasId );
            if ( registrantPerson == null )
            {
                return Refuse( result, "That person is not in your family." );
            }

            // By person, not alias: the line keeps the alias it was added with, which stops being
            // the primary one when staff merge the camper's record (a child a parent added is a
            // Pending record, often merged).
            var registrantAliasIds = new PersonAliasService( _rockContext ).Queryable()
                .Where( a => a.PersonId == registrantPerson.Id )
                .Select( a => a.Id )
                .ToList();
            if ( existing != null && !registrantAliasIds.Contains( existing.CartRegistrant.PersonAliasId ) )
            {
                return Refuse( result, "The person on a registration can't be changed. Remove it and add the other person instead." );
            }

            var catalog = new CatalogService( _rockContext );
            var option = catalog.GetOpenInstance( registrationInstanceId, out var template );
            if ( option == null )
            {
                return Refuse( result, "That option is no longer open for registration." );
            }

            if ( existing != null && template.Template.Id != existing.RegistrationTemplateId )
            {
                return Refuse( result, "A registration can only move to another option of the same registration." );
            }

            var band = GradeBands.ForPerson( registrantPerson );
            if ( !Eligibility.IsVariantEligible( new global::org.secc.RegistrationCart.Domain.Entities.OfferingVariant { EligibleGradeBands = option.Bands }, band ) )
            {
                return Refuse( result, $"{registrantPerson.FullName} ({GradeBands.Friendly( band )}) is not eligible for {option.Instance.Name}." );
            }

            // The camper's cart registrant, if they have one already; a new one is saved with the line.
            var registrant = existing?.CartRegistrant ?? cart?.Registrants.FirstOrDefault( r => registrantAliasIds.Contains( r.PersonAliasId ) );
            var camperName = registrant?.DisplayName ?? registrantPerson.FullName;
            var otherLineId = lineItemId ?? 0;
            if ( registrant != null && cart.LineItems.Any( l => l.CartRegistrantId == registrant.Id && l.RegistrationInstanceId == option.Instance.Id && l.Id != otherLineId ) )
            {
                return Refuse( result, $"{camperName} is already in your cart for {option.Instance.Name}." );
            }

            var duplicate = DuplicateRegistration( _rockContext, registrantPerson.Id, option.Instance.Id, option.Instance.Name, camperName, cart?.Id ?? 0 );
            if ( duplicate != null )
            {
                return Refuse( result, duplicate );
            }

            // Seat or wait list, counted the way checkout counts: this cart's lines for the option
            // in cart order (a new line last, an edited one keeps its place). A full camp takes the
            // camper on its wait list when Rock's template allows one.
            var sameOption = existing != null && existing.RegistrationInstanceId == option.Instance.Id;
            var probe = new CartLineItem { Id = existing?.Id ?? 0, RegistrationInstanceId = option.Instance.Id };
            var optionLines = cart?.LineItems.Where( l => l.RegistrationInstanceId == option.Instance.Id && l.Id != probe.Id ).ToList() ?? new List<CartLineItem>();
            var seatPlan = new SeatPlanner( _rockContext ).Plan( cart?.Id ?? 0, optionLines.Concat( new[] { probe } ) );
            if ( !seatPlan.TryGetValue( probe, out var place ) || place == SeatPlace.Refused )
            {
                return Refuse( result, $"{option.Instance.Name} is full." );
            }

            result.IsWaitList = place == SeatPlace.WaitList;

            // Locked fields keep the value on file: that's what the document, the discount code
            // workflow and checkout all see.
            var forms = new RegistrationForms( _rockContext );
            var groupId = catalog.GetLinkedGroupId( option.Instance.Id );
            var answers = forms.Normalize( template.Template, registrantPerson, groupId, RegistrationForms.TemplateAnswers( template.Template, fieldValues ) );
            var addOns = new List<CartLineItemAddOn>();
            var requested = new HashSet<int>( feeItemIds ?? Enumerable.Empty<int>() );

            // Items with a Maximum Usage in Rock: what's left for this camper, after the cart's
            // other campers for the option.
            var remaining = FeeItemsLeftForLine( cart, option.Instance, otherLineId );
            result.FeeItemsRemaining = remaining.ToDictionary( r => r.Key, r => Math.Max( 0, r.Value ) );
            bool SoldOut( CatalogService.CatalogFeeItem item ) =>
                remaining.TryGetValue( item.Item.Id, out var left ) && left <= 0;

            foreach ( var fee in template.Fees )
            {
                var eligibleItems = fee.Items.Where( i => Eligibility.IsAddOnEligible( new global::org.secc.RegistrationCart.Domain.Entities.AddOnItem { EligibleGradeBands = i.Bands }, band ) ).ToList();
                var availableItems = eligibleItems.Where( i => !SoldOut( i ) ).ToList();
                var chosen = fee.Items.Where( i => requested.Contains( i.Item.Id ) ).ToList();

                // Rock's required single-item fees are mandatory: always include them (while
                // there are any left).
                if ( fee.IsLocked && availableItems.Any() && chosen.Count == 0 )
                {
                    chosen = new List<CatalogService.CatalogFeeItem> { availableItems.First() };
                }

                // As Rock: a required fee whose items are all sold out stops being required.
                if ( fee.IsRequired && availableItems.Any() && chosen.Count == 0 )
                {
                    return Refuse( result, $"Please choose an option for \"{fee.Fee.Name}\"." );
                }

                if ( fee.Mode == SelectionMode.Single && chosen.Count > 1 )
                {
                    return Refuse( result, $"Only one option may be chosen for \"{fee.Fee.Name}\"." );
                }

                foreach ( var item in chosen )
                {
                    if ( !eligibleItems.Contains( item ) )
                    {
                        return Refuse( result, $"\"{item.Item.Name}\" is not available for {camperName}." );
                    }

                    if ( SoldOut( item ) )
                    {
                        return Refuse( result, $"\"{item.Item.Name}\" is sold out." );
                    }

                    // An item the line already had keeps the price it was added at.
                    var kept = existing?.AddOns.FirstOrDefault( a => a.RegistrationTemplateFeeItemId == item.Item.Id );
                    addOns.Add( new CartLineItemAddOn
                    {
                        RegistrationTemplateFeeItemId = item.Item.Id,
                        SnapshotName = kept?.SnapshotName ?? item.Item.Name.Truncate( 200 ),
                        SnapshotPrice = kept?.SnapshotPrice ?? item.Item.Cost,
                        DiscountApplies = kept?.DiscountApplies ?? fee.Fee.DiscountApplies
                    } );
                }
            }

            // The template's required number of extras (Southeast Kids camps: exactly 3 tracks),
            // counted over what is open to this camper.
            var countProblem = CatalogService.AddOnCountProblem( template.RequiredAddOnCount, template.Template.FeeTerm, template.Fees,
                i => Eligibility.IsAddOnEligible( new global::org.secc.RegistrationCart.Domain.Entities.AddOnItem { EligibleGradeBands = i.Bands }, band ) && !SoldOut( i ),
                addOns.Select( a => a.RegistrationTemplateFeeItemId ).ToList() );
            if ( countProblem != null )
            {
                return Refuse( result, countProblem );
            }

            // The template's questions, for where the camper is placed: never trust the browser's
            // idea of which ones it had to ask.
            var answerProblems = forms.CheckAnswers( template.Template, registrantPerson, groupId, answers, place == SeatPlace.WaitList );
            if ( answerProblems.Any() )
            {
                return Refuse( result, string.Join( " ", answerProblems ) );
            }

            var answersChanged = existing == null || !sameOption
                || RegistrationForms.AnswersKey( template.Template, answers ) != RegistrationForms.AnswersKey( template.Template, RegistrationForms.FromJson( existing.FieldValuesJson ) );

            // The line's discount code. A code the discount code workflow applied stays, and can't
            // be swapped, while the option and answers it was made for stay the same. When they
            // change, the workflow runs again on save: no code (the family no longer asks for
            // assistance) removes it and frees the box; a code brings back the line's first one.
            var discounts = new TemplateDiscounts( _rockContext );
            var otherCartLines = cart?.LineItems.Where( l => l.Id != otherLineId ).ToList() ?? new List<CartLineItem>();
            var keepsLockedCode = existing != null && existing.IsTemplateDiscountLocked && !answersChanged;
            var typedCode = ( discountCode ?? "" ).Trim();
            TemplateDiscounts.UsableCode typed = null;
            if ( keepsLockedCode )
            {
                if ( typedCode.IsNotNullOrWhiteSpace() && !DiscountRules.SameCode( typedCode, existing.TemplateDiscountCode ) )
                {
                    return Refuse( result, $"The '{existing.TemplateDiscountCode}' {TemplateDiscounts.Term( template.Template )} on this registration can't be changed." );
                }
            }
            else if ( typedCode.IsNotNullOrWhiteSpace() )
            {
                var problem = discounts.Check( template.Template, option.Instance.Id, typedCode, otherCartLines, cart?.Id ?? 0, out typed );
                if ( problem != null )
                {
                    return Refuse( result, problem );
                }
            }

            if ( !save )
            {
                return result;
            }

            // A template that requires its document signed inline: the line must carry a signature
            // made for this option and these answers (the line's earlier one carries over while
            // they still match).
            var signatures = new RegistrationSignatures( _rockContext );
            string signature = null;
            if ( signatures.RequiredDocument( template.Template ) != null )
            {
                signature = signatureData.IsNotNullOrWhiteSpace() ? signatureData : existing?.SignatureData;
                if ( !signatures.IsUsable( template.Template, registrantPerson, signature, option.Instance.Id, answers ) )
                {
                    result.NeedsSignature = true;
                    return Refuse( result, "Please sign the document before adding to the cart." );
                }
            }

            if ( registrant == null )
            {
                registrant = new CartRegistrant
                {
                    CartId = cart.Id,
                    PersonAliasId = registrantPerson.PrimaryAliasId.Value,
                    FirstName = registrantPerson.NickName.IsNotNullOrWhiteSpace() ? registrantPerson.NickName : registrantPerson.FirstName,
                    LastName = registrantPerson.LastName,
                    GradeBand = band
                };
                new CartRegistrantService( _rockContext ).Add( registrant );
            }

            var line = existing ?? new CartLineItem
            {
                CartId = cart.Id,
                CartRegistrant = registrant,
                RegistrationTemplateId = template.Template.Id
            };
            var leftInstanceId = existing != null && !sameOption ? existing.RegistrationInstanceId : ( int? ) null;
            line.SnapshotBasePrice = sameOption ? existing.SnapshotBasePrice : option.Price;
            line.IsWaitList = place == SeatPlace.WaitList;
            line.RegistrationInstanceId = option.Instance.Id;
            line.FieldValuesJson = RegistrationForms.ToJson( answers );
            line.SignatureData = signature;

            // Uploaded files are temporary until an attribute value points at them, which is not
            // until checkout; Rock Cleanup deletes temporary files after a day, and a line can
            // wait in the cart far longer.
            forms.KeepUploadedFiles( template.Template, RegistrationForms.FromJson( line.FieldValuesJson ) );

            // The cart's other campers for the option, and for the option this line left, take
            // their places again (one behind it on the wait list may move up).
            ApplyPlan( seatPlan, optionLines );
            if ( leftInstanceId.HasValue )
            {
                Replace( cart, leftInstanceId.Value, line.Id );
            }

            if ( existing != null )
            {
                new CartLineItemAddOnService( _rockContext ).DeleteRange( existing.AddOns.ToList() );
            }

            foreach ( var addOn in addOns )
            {
                line.AddOns.Add( addOn );
            }

            if ( !keepsLockedCode )
            {
                // As RegistrationEntry: the template's automatic discount first; only without one,
                // the discount code workflow (financial assistance), once the line is otherwise
                // valid and again only when the option or answers changed. Its code locks the
                // line's code; otherwise a typed code replaces an automatic one.
                TemplateDiscounts.UsableCode applied = null;
                var locked = false;
                var auto = discounts.FirstAutoApply( template.Template, option.Instance.Id, otherCartLines, cart.Id );
                if ( auto == null && answersChanged )
                {
                    var made = DiscountCodeWorkflow.Run( discountCodeWorkflowGuid, option.Instance.Id, _person, registrantPerson, answers, line.SnapshotBasePrice + addOns.Sum( a => a.SnapshotPrice ) );
                    if ( made != null )
                    {
                        applied = new TemplateDiscounts.UsableCode { Code = made.Code, Amount = made.Amount, Percentage = made.Percentage };
                        locked = true;

                        // Answers changed but still asking for assistance (or asking again after
                        // turning it off): the line keeps its first workflow code, set to the value
                        // the workflow just worked out (a new "how much" answer), and the code just
                        // made (unused) is removed.
                        if ( line.WorkflowDiscountCode.IsNotNullOrWhiteSpace() && !DiscountRules.SameCode( line.WorkflowDiscountCode, made.Code )
                            && discounts.Check( template.Template, option.Instance.Id, line.WorkflowDiscountCode, otherCartLines, cart.Id, out var original ) == null )
                        {
                            var revalued = discounts.SetValue( template.Template.Id, original.Code, made.Amount, made.Percentage );
                            if ( revalued != null )
                            {
                                discounts.RemoveUnused( template.Template.Id, made.Code, cart.CreatedDateTime );
                                applied = revalued;
                            }
                        }

                        line.WorkflowDiscountCode = applied.Code;
                    }
                }

                if ( locked )
                {
                    if ( typed != null && !DiscountRules.SameCode( typed.Code, applied.Code ) )
                    {
                        result.DiscountNotice = $"The '{applied.Code}' {TemplateDiscounts.Term( template.Template )} was applied to {CheckoutProcessor.Possessive( camperName )} registration, so '{typed.Code}' can't be used with it.";
                    }
                }
                else
                {
                    applied = typed ?? auto;
                }

                line.TemplateDiscountCode = applied?.Code;
                line.TemplateDiscountAmount = applied?.Amount ?? 0m;
                line.TemplateDiscountPercentage = applied?.Percentage ?? 0m;
                line.IsTemplateDiscountLocked = locked;
            }

            if ( existing == null )
            {
                new CartLineItemService( _rockContext ).Add( line );
            }

            if ( !SaveIfOpen( _rockContext, cart.Id ) )
            {
                return Refuse( result, CheckingOutMessage );
            }

            result.Line = line;
            return result;
        }

        private const string CheckingOutMessage = "Your cart is being checked out, so it can't be changed right now.";

        /// <summary>
        /// Saves the context's changes to a cart's lines only while the cart is still open, in
        /// one transaction that first writes the cart row (its last-changed time) on that
        /// condition. A checkout claims the cart by writing the same row, so the two can't
        /// overlap: a change saved first is in the cart the checkout then reads, and a change
        /// that comes after the claim is refused (false, nothing saved) instead of landing on a
        /// cart that is being charged or has been registered.
        /// </summary>
        public static bool SaveIfOpen( RockContext rockContext, int cartId )
        {
            var saved = false;
            rockContext.WrapTransaction( () =>
            {
                var rowsAffected = rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [_org_secc_RegistrationCart_Cart] SET [ModifiedDateTime] = @Now WHERE [Id] = @CartId AND [Status] = @Open",
                    new SqlParameter( "@Now", SqlDbType.DateTime ) { Value = RockDateTime.Now },
                    new SqlParameter( "@CartId", SqlDbType.Int ) { Value = cartId },
                    new SqlParameter( "@Open", SqlDbType.Int ) { Value = ( int ) CartStatus.Open } );
                if ( rowsAffected == 1 )
                {
                    rockContext.SaveChanges();
                    saved = true;
                }
            } );

            return saved;
        }

        private static SaveLineResult Refuse( SaveLineResult result, string message )
        {
            result.ErrorMessage = message;
            return result;
        }

        /// <summary>
        /// Removes a line from the person's open cart. Returns why it couldn't be (the cart is
        /// being checked out, so the line stays and may be charged), or null: it was removed, or
        /// it isn't a line of theirs at all.
        /// </summary>
        public string RemoveLineItem( int lineItemId )
        {
            var cart = GetOpenCart();
            var line = cart?.LineItems.FirstOrDefault( l => l.Id == lineItemId );
            if ( line == null )
            {
                // Claimed by a checkout before this request read it: no longer in an open cart.
                var aliasIds = AliasIds();
                return new CartLineItemService( _rockContext ).Queryable().AsNoTracking()
                    .Any( l => l.Id == lineItemId && l.Cart.Status == CartStatus.Processing && aliasIds.Contains( l.Cart.OwnerPersonAliasId ) )
                    ? CheckingOutMessage
                    : null;
            }

            var registrantId = line.CartRegistrantId;
            var instanceId = line.RegistrationInstanceId;
            var templateId = line.RegistrationTemplateId;
            var workflowCode = line.WorkflowDiscountCode;
            new CartLineItemService( _rockContext ).Delete( line );
            Replace( cart, instanceId, lineItemId );
            if ( !SaveIfOpen( _rockContext, cart.Id ) )
            {
                // Being checked out: the line stays.
                return CheckingOutMessage;
            }

            // The financial assistance code made for the line goes with it, so it can't be typed
            // on a later registration.
            if ( workflowCode.IsNotNullOrWhiteSpace() )
            {
                new TemplateDiscounts( _rockContext ).RemoveUnused( templateId, workflowCode, cart.CreatedDateTime );
                _rockContext.SaveChanges();
            }

            if ( !new CartLineItemService( _rockContext ).Queryable().Any( l => l.CartRegistrantId == registrantId ) )
            {
                var registrantService = new CartRegistrantService( _rockContext );
                var registrant = registrantService.Get( registrantId );
                if ( registrant != null )
                {
                    registrantService.Delete( registrant );
                    _rockContext.SaveChanges();
                }
            }

            return null;
        }

        /// <summary>
        /// Places the cart's lines for <paramref name="instanceId"/> again, without the line
        /// <paramref name="leavingLineId"/> that left it (unsaved). Lines that would be refused
        /// keep their place; checkout reports them.
        /// </summary>
        private void Replace( Cart cart, int instanceId, int leavingLineId )
        {
            var lines = cart.LineItems.Where( l => l.RegistrationInstanceId == instanceId && l.Id != leavingLineId ).ToList();
            if ( lines.Any() )
            {
                ApplyPlan( new SeatPlanner( _rockContext ).Plan( cart.Id, lines ), lines );
            }
        }

        private static void ApplyPlan( Dictionary<CartLineItem, SeatPlace> plan, IEnumerable<CartLineItem> lines )
        {
            foreach ( var line in lines )
            {
                if ( plan.TryGetValue( line, out var place ) && place != SeatPlace.Refused )
                {
                    line.IsWaitList = place == SeatPlace.WaitList;
                }
            }
        }

        #endregion
    }
}
