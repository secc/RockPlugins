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
using Rock.ViewModels.Blocks.Event.RegistrationEntry;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Utility;

// Bags/boxes cross the wire to the Obsidian (Vue) blocks. Enums travel as ints so the
// TypeScript side stays independent of the C# enum types; see src/shared/enums.partial.ts.
namespace org.secc.RegistrationCart.ViewModels
{
    #region Shared

    public class NavigationBag
    {
        public bool IsSignedIn { get; set; }
        public string LoginUrl { get; set; }
        public string CatalogUrl { get; set; }
        public string CartUrl { get; set; }
        public string CheckoutUrl { get; set; }
        public int CartItemCount { get; set; }
        /// <summary>
        /// Set when an earlier checkout of the person's may have taken a payment without
        /// finishing: every page warns them not to pay again until the office has checked.
        /// </summary>
        public string PendingCheckoutNotice { get; set; }
    }

    public class PricedCartBag
    {
        /// <summary>The cart's id (null when the person has no cart).</summary>
        public int? CartId { get; set; }
        public List<PricedLineBag> Lines { get; set; } = new List<PricedLineBag>();
        public List<AppliedDiscountBag> Discounts { get; set; } = new List<AppliedDiscountBag>();
        public decimal Subtotal { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal Total { get; set; }
        public int ItemCount { get; set; }
    }

    public class PricedLineBag
    {
        public int LineItemId { get; set; }
        public int RegistrantId { get; set; }
        public string RegistrantName { get; set; }
        public string OfferingTitle { get; set; }
        public string VariantName { get; set; }
        /// <summary>Event dates, e.g. "Jul 5–9, 2027" (empty when unknown).</summary>
        public string DateText { get; set; }
        public decimal BasePrice { get; set; }
        public List<PricedAddOnBag> AddOns { get; set; } = new List<PricedAddOnBag>();
        public decimal LineTotal { get; set; }
        /// <summary>On the wait list: nothing is due now (prices are zero).</summary>
        public bool IsWaitList { get; set; }
        /// <summary>The offering page in edit mode for this line (empty when not linked).</summary>
        public string EditUrl { get; set; }
        /// <summary>What stops this line checking out (e.g. answers it still owes), or empty.</summary>
        public string Problem { get; set; }
        /// <summary>The line's discount code (its registration's one code), or empty. None on a wait-listed line.</summary>
        public string DiscountCode { get; set; }
        /// <summary>What the line's code takes off.</summary>
        public decimal DiscountAmount { get; set; }
    }

    public class PricedAddOnBag
    {
        public string Name { get; set; }
        public decimal Price { get; set; }
    }

    /// <summary>A discount code in the order summary, summed over the lines that use it.</summary>
    public class AppliedDiscountBag
    {
        public string Code { get; set; }
        public decimal Amount { get; set; }
    }

    #endregion

    #region Catalog

    public class CatalogInitializationBox
    {
        public NavigationBag Navigation { get; set; }
        public string Heading { get; set; }
        public string Intro { get; set; }
        public List<OfferingSummaryBag> Offerings { get; set; } = new List<OfferingSummaryBag>();
        /// <summary>The catalog's cards: one per camp (several templates), or per template that is not a camp.</summary>
        public List<CampBag> Camps { get; set; } = new List<CampBag>();
        /// <summary>The signed-in person's family, to offer each one what they may register for.</summary>
        public List<CampPersonBag> People { get; set; } = new List<CampPersonBag>();
        /// <summary>The signed-in person's campus, preselected on a camp.</summary>
        public int? FamilyCampusId { get; set; }
        /// <summary>The global setting: a camper already registered for an option can't be added for it again.</summary>
        public bool PreventDuplicateRegistrations { get; set; }
        public bool CanAddFamilyMembers { get; set; }
        /// <summary>Rock's school grades (value = grade offset), for a new child.</summary>
        public List<Rock.ViewModels.Utility.ListItemBag> GradeOptions { get; set; } = new List<Rock.ViewModels.Utility.ListItemBag>();
    }

    /// <summary>One catalog card: a camp read from the registration names, or a single template.</summary>
    public class CampBag
    {
        public string Key { get; set; }
        public string Title { get; set; }
        /// <summary>The season, e.g. "2026" (empty for a template that is not a camp).</summary>
        public string Year { get; set; }
        /// <summary>Rock category name, for a template that is not a camp.</summary>
        public string TypeText { get; set; }
        /// <summary>Leader and ops-team registrations, listed apart from camper registrations.</summary>
        public bool IsServing { get; set; }
        public string Description { get; set; }
        public string ImageUrl { get; set; }
        public decimal MinPrice { get; set; }
        /// <summary>The campuses this camp has an option for (options with no campus are for every campus).</summary>
        public List<CampCampusBag> Campuses { get; set; } = new List<CampCampusBag>();
        public List<CampOptionBag> Options { get; set; } = new List<CampOptionBag>();
    }

    public class CampCampusBag
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>One open registration instance of a camp, with what decides who it is for.</summary>
    public class CampOptionBag
    {
        /// <summary>RegistrationInstance id.</summary>
        public int InstanceId { get; set; }
        /// <summary>The offering page of the instance's template.</summary>
        public string DetailUrl { get; set; }
        public string Name { get; set; }
        /// <summary>Who the template is for, e.g. "Student Under 18".</summary>
        public string RoleText { get; set; }
        /// <summary>Null = every campus.</summary>
        public int? CampusId { get; set; }
        public string CampusName { get; set; }
        public decimal Price { get; set; }
        public string SessionText { get; set; }
        public int EligibleGradeBands { get; set; }
        public int? MinAge { get; set; }
        public int? MaxAge { get; set; }
        public int? SpotsRemaining { get; set; }
        public bool WaitListEnabled { get; set; }
    }

    public class CampPersonBag
    {
        public int PersonAliasId { get; set; }
        public string FullName { get; set; }
        public int GradeBand { get; set; }
        public string GradeText { get; set; }
        public int? Age { get; set; }
        public bool IsSelf { get; set; }
        /// <summary>What this person is already registered for among the catalog's camps.</summary>
        public List<CampRegistrationBag> Registrations { get; set; } = new List<CampRegistrationBag>();
        /// <summary>RegistrationInstance ids this person has in the open cart.</summary>
        public List<int> InCartInstanceIds { get; set; } = new List<int>();
    }

    /// <summary>A registration a family member already has for one of the catalog's camps.</summary>
    public class CampRegistrationBag
    {
        public string CampKey { get; set; }
        /// <summary>RegistrationInstance id (it may be closed, so not among the camp's options).</summary>
        public int InstanceId { get; set; }
        public string CampusName { get; set; }
        public bool IsWaitList { get; set; }
    }

    /// <summary>A Rock RegistrationTemplate as a catalog card.</summary>
    public class OfferingSummaryBag
    {
        public string IdKey { get; set; }
        public string DetailUrl { get; set; }
        /// <summary>Rock category name (e.g. "Camps"), shown as the card's pill.</summary>
        public string OfferingTypeText { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string ImageUrl { get; set; }
        public string DateText { get; set; }
        public decimal MinPrice { get; set; }
        public int OptionCount { get; set; }
        public List<string> CampusNames { get; set; } = new List<string>();
    }

    #endregion

    #region Offering detail

    public class OfferingDetailInitializationBox
    {
        public NavigationBag Navigation { get; set; }
        public OfferingBag Offering { get; set; }
        public List<RegistrantOptionBag> People { get; set; } = new List<RegistrantOptionBag>();
        public bool CanAddFamilyMembers { get; set; }
        /// <summary>Grades a new child can be given (value = Rock's grade offset).</summary>
        public List<Rock.ViewModels.Utility.ListItemBag> GradeOptions { get; set; } = new List<Rock.ViewModels.Utility.ListItemBag>();
        public string ErrorMessage { get; set; }
        /// <summary>Set when the page edits a line already in the cart (LineId page parameter).</summary>
        public EditLineBag EditLine { get; set; }
        /// <summary>
        /// The offering page of the next person the family chose with this one on the camp's
        /// page (the Next page parameter), or empty: where the page goes once this camper is added.
        /// </summary>
        public string NextUrl { get; set; }
    }

    /// <summary>A cart line's choices, to edit them on the offering page.</summary>
    public class EditLineBag
    {
        public int LineItemId { get; set; }
        public int PersonAliasId { get; set; }
        public int RegistrationInstanceId { get; set; }
        /// <summary>The line is on its option's wait list (it keeps its place while the option stays the same).</summary>
        public bool IsWaitList { get; set; }
        public List<int> FeeItemIds { get; set; } = new List<int>();
        /// <summary>The saved answers, keyed by form field Guid, as the browser sent them (over the person's current values and the forms' defaults).</summary>
        public Dictionary<Guid, object> FieldValues { get; set; } = new Dictionary<Guid, object>();
        /// <summary>Fields locked because the person already has a value ("lock if values exist"): shown, not editable.</summary>
        public List<Guid> LockedFieldGuids { get; set; } = new List<Guid>();
        /// <summary>The line's discount code, or empty.</summary>
        public string DiscountCode { get; set; }
        /// <summary>The code came from the discount code workflow (financial assistance): shown, not editable, while the option and answers stay the same.</summary>
        public bool IsDiscountCodeLocked { get; set; }
    }

    /// <summary>What GetStartingValues returns for a family member and an option.</summary>
    public class StartingValuesBag
    {
        /// <summary>Starting answers, keyed by form field Guid.</summary>
        public Dictionary<Guid, object> FieldValues { get; set; } = new Dictionary<Guid, object>();
        /// <summary>Fields locked because the person already has a value: shown, not editable.</summary>
        public List<Guid> LockedFieldGuids { get; set; } = new List<Guid>();
    }

    /// <summary>A Rock RegistrationTemplate with its open instances (options) and fees (add-ons).</summary>
    public class OfferingBag
    {
        public string IdKey { get; set; }
        public string OfferingTypeText { get; set; }
        public string RegistrantTerm { get; set; }
        /// <summary>What the template calls its fees (Rock's Fee Term), e.g. "Track Times"; the extras step's heading.</summary>
        public string FeeTerm { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string ImageUrl { get; set; }
        public string DateText { get; set; }
        public List<VariantBag> Variants { get; set; } = new List<VariantBag>();
        public List<AddOnGroupBag> AddOnGroups { get; set; } = new List<AddOnGroupBag>();
        /// <summary>The template's registration forms, as Rock's RegistrationEntry sends them.</summary>
        public List<RegistrationEntryFormBag> Forms { get; set; } = new List<RegistrationEntryFormBag>();
        /// <summary>Choices for the person fields that are drop-downs (only those the forms use).</summary>
        public FormListsBag FormLists { get; set; } = new FormListsBag();
        /// <summary>The template requires its signature document to be signed inline.</summary>
        public bool RequiresSignature { get; set; }
        /// <summary>Drawn (true) or typed signature.</summary>
        public bool IsSignatureDrawn { get; set; }
        /// <summary>What Rock calls the document, e.g. "Release" or "Waiver".</summary>
        public string SignatureDocumentTerm { get; set; }
        /// <summary>The template has discount codes, so the page asks for one (as Rock's RegistrationEntry does).</summary>
        public bool HasDiscountCodes { get; set; }
        /// <summary>What the template calls a discount code (Rock's Discount Code Term).</summary>
        public string DiscountCodeTerm { get; set; }
    }

    /// <summary>Drop-down choices for person fields, as Rock's RegistrationEntry provides them.</summary>
    public class FormListsBag
    {
        public List<ListItemBag> Campuses { get; set; } = new List<ListItemBag>();
        public List<ListItemBag> Grades { get; set; } = new List<ListItemBag>();
        public List<ListItemBag> MaritalStatuses { get; set; } = new List<ListItemBag>();
        public List<ListItemBag> ConnectionStatuses { get; set; } = new List<ListItemBag>();
        public List<ListItemBag> Races { get; set; } = new List<ListItemBag>();
        public List<ListItemBag> Ethnicities { get; set; } = new List<ListItemBag>();
    }

    /// <summary>A Rock RegistrationInstance.</summary>
    public class VariantBag
    {
        /// <summary>RegistrationInstance id.</summary>
        public int Id { get; set; }
        public string Name { get; set; }
        public decimal BasePrice { get; set; }
        public int? CampusId { get; set; }
        public string CampusName { get; set; }
        /// <summary>Event dates, e.g. "Jul 5–9, 2027" (empty when unknown).</summary>
        public string SessionText { get; set; }
        /// <summary>"Register by Jun 30" (empty when the window has no end).</summary>
        public string DeadlineText { get; set; }
        public int EligibleGradeBands { get; set; }
        public int? SpotsRemaining { get; set; }
        /// <summary>When full, a camper can still be added to the wait list (Rock template setting).</summary>
        public bool WaitListEnabled { get; set; }
        /// <summary>Fee items with a Maximum Usage in Rock, by fee item id: how many are left for this option (0 = none remaining).</summary>
        public Dictionary<int, int> FeeItemsRemaining { get; set; } = new Dictionary<int, int>();
    }

    /// <summary>A Rock RegistrationTemplateFee.</summary>
    public class AddOnGroupBag
    {
        /// <summary>RegistrationTemplateFee id.</summary>
        public int Id { get; set; }
        public string Name { get; set; }
        public bool IsRequired { get; set; }
        /// <summary>Required single-item fee: always included, shown checked and disabled.</summary>
        public bool IsLocked { get; set; }
        public int SelectionMode { get; set; }
        public List<AddOnItemBag> Items { get; set; } = new List<AddOnItemBag>();
    }

    /// <summary>A Rock RegistrationTemplateFeeItem.</summary>
    public class AddOnItemBag
    {
        /// <summary>RegistrationTemplateFeeItem id.</summary>
        public int Id { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
        public int EligibleGradeBands { get; set; }
    }

    public class RegistrantOptionBag
    {
        public int PersonAliasId { get; set; }
        public string FullName { get; set; }
        public int GradeBand { get; set; }
        public string GradeText { get; set; }
        public bool IsSelf { get; set; }
        public bool IsInCart { get; set; }
    }

    public class AddToCartRequestBag
    {
        public int PersonAliasId { get; set; }
        public int RegistrationInstanceId { get; set; }
        public List<int> FeeItemIds { get; set; } = new List<int>();
        /// <summary>Answers to the template's forms, keyed by form field Guid.</summary>
        public Dictionary<Guid, object> FieldValues { get; set; } = new Dictionary<Guid, object>();
        /// <summary>The signed document, as SignDocument returned it.</summary>
        public string SignatureData { get; set; }
        /// <summary>A still-valid document the person signed before (instead of signing again).</summary>
        public Guid? ExistingSignatureDocumentGuid { get; set; }
        /// <summary>UpdateCartLine only: the line being changed.</summary>
        public int? LineItemId { get; set; }
        /// <summary>The discount code the family typed for this registration, or empty.</summary>
        public string DiscountCode { get; set; }
    }

    /// <summary>What AddToCart and CheckCartLine return: the navigation once added, or why not.</summary>
    public class AddToCartResultBag
    {
        public NavigationBag Navigation { get; set; }
        public string ErrorMessage { get; set; }
        /// <summary>
        /// Where the server places the camper (null when it didn't get that far). The page shows
        /// the form for that placement: a camper who gets a seat answers the questions
        /// wait-listed registrants skip.
        /// </summary>
        public bool? IsWaitList { get; set; }
        /// <summary>The typed code wasn't used because the discount code workflow applied the registration's code.</summary>
        public string DiscountNotice { get; set; }
        /// <summary>See <see cref="OfferingDetailInitializationBox.NextUrl"/>, now that this camper is in the cart.</summary>
        public string NextUrl { get; set; }
    }

    /// <summary>What UpdateCartLine returns: the navigation once saved, why not, or that a new signature is needed first.</summary>
    public class UpdateCartLineResultBag
    {
        public NavigationBag Navigation { get; set; }
        /// <summary>The option or answers changed from what was signed: sign again, then save.</summary>
        public bool NeedsSignature { get; set; }
        public string ErrorMessage { get; set; }
        /// <summary>Where the server places the camper; see <see cref="AddToCartResultBag.IsWaitList"/>.</summary>
        public bool? IsWaitList { get; set; }
        /// <summary>See <see cref="AddToCartResultBag.DiscountNotice"/>.</summary>
        public string DiscountNotice { get; set; }
    }

    /// <summary>Arguments for the signature document actions.</summary>
    public class SignatureRequestBag
    {
        public int PersonAliasId { get; set; }
        public int RegistrationInstanceId { get; set; }
        public Dictionary<Guid, object> FieldValues { get; set; } = new Dictionary<Guid, object>();
        /// <summary>SignDocument only: the HTML that was signed and the token it came with.</summary>
        public string DocumentHtml { get; set; }
        public string SecurityToken { get; set; }
        public ElectronicSignatureValueViewModel Signature { get; set; }
    }

    public class AddFamilyMemberRequestBag
    {
        public string FirstName { get; set; }
        public string LastName { get; set; }
        /// <summary>yyyy-MM-dd.</summary>
        public string BirthDate { get; set; }
        /// <summary>Rock's grade offset (a School Grades value), or null when not in school yet.</summary>
        public int? GradeOffset { get; set; }
    }

    #endregion

    #region Cart + checkout

    public class CartInitializationBox
    {
        public NavigationBag Navigation { get; set; }
        public PricedCartBag Cart { get; set; }
        /// <summary>The family, once something is in the cart: who is going and who isn't yet (empty when the block's setting is off).</summary>
        public List<FamilyMemberBag> Family { get; set; } = new List<FamilyMemberBag>();
    }

    /// <summary>What a cart page action returns: the cart as it is now, or why the action failed.</summary>
    public class CartResultBag
    {
        public string ErrorMessage { get; set; }
        public PricedCartBag Cart { get; set; }
        /// <summary>See <see cref="CartInitializationBox.Family"/>; sent with <see cref="Cart"/>.</summary>
        public List<FamilyMemberBag> Family { get; set; } = new List<FamilyMemberBag>();
    }

    /// <summary>A family member on the cart page: what they're going to, or what they could be registered for.</summary>
    public class FamilyMemberBag
    {
        public int PersonAliasId { get; set; }
        public string FullName { get; set; }
        /// <summary>What they have in the cart or are registered for.</summary>
        public List<FamilyCampBag> Camps { get; set; } = new List<FamilyCampBag>();
        /// <summary>For someone with nothing yet: the camps they could be registered for, each with its link.</summary>
        public List<FamilySuggestionBag> Suggestions { get; set; } = new List<FamilySuggestionBag>();
        /// <summary>A child with no grade on file, which is why no camp can be suggested for them.</summary>
        public bool HasNoGrade { get; set; }
    }

    /// <summary>A registration a family member has: a line in the cart, or one already made.</summary>
    public class FamilyCampBag
    {
        public string Title { get; set; }
        public string CampusName { get; set; }
        /// <summary>In the cart, not paid for yet (else registered).</summary>
        public bool IsInCart { get; set; }
        public bool IsWaitList { get; set; }
        /// <summary>On an earlier checkout whose payment hasn't been confirmed.</summary>
        public bool IsPaymentPending { get; set; }
    }

    /// <summary>A camp a family member could be registered for.</summary>
    public class FamilySuggestionBag
    {
        public string Title { get; set; }
        /// <summary>The campus and who the option is for, e.g. "Blankenbaker · Student Under 18"; or what is left to choose.</summary>
        public string DetailText { get; set; }
        /// <summary>
        /// The option's offering page with the person and option chosen, when one option is
        /// theirs; else the camp's page on the catalog with the person (and campus) chosen.
        /// </summary>
        public string Url { get; set; }
        /// <summary>The option is full: the link adds them to its wait list.</summary>
        public bool IsWaitList { get; set; }
    }

    public class CheckoutInitializationBox
    {
        public NavigationBag Navigation { get; set; }
        public PricedCartBag Cart { get; set; }

        /// <summary>Rock-hosted payment control (when the gateway supports Obsidian).</summary>
        public GatewayControlBag GatewayControl { get; set; }

        /// <summary>Fallback: direct gotnpgateway/My Well tokenizer settings.</summary>
        public TokenizerSettingsBag Tokenizer { get; set; }

        public string PayerName { get; set; }
        public string PayerEmail { get; set; }
        public List<string> Problems { get; set; } = new List<string>();
        /// <summary>Changes made as the page loaded (a camper moved onto or off a wait list), to point out.</summary>
        public List<string> Notices { get; set; } = new List<string>();
    }

    public class TokenizerSettingsBag
    {
        public string ScriptUrl { get; set; }
        public string GatewayUrl { get; set; }
        public string PublicKey { get; set; }
    }

    public class CheckoutRequestBag
    {
        public string GatewayToken { get; set; }
        /// <summary>The total the shopper was shown. Checkout is refused if the cart no longer prices to it.</summary>
        public decimal ExpectedTotal { get; set; }
        /// <summary>The cart the shopper was shown (<see cref="PricedCartBag.CartId"/>). Checkout is refused if their open cart is another one.</summary>
        public int? CartId { get; set; }
    }

    public class CheckoutResultBag
    {
        public bool Success { get; set; }
        public bool AlreadyProcessed { get; set; }
        public bool IsDeclined { get; set; }
        /// <summary>The cart no longer matched what the shopper was shown; nothing was charged. <see cref="Cart"/> holds it as it is now.</summary>
        public bool CartChanged { get; set; }
        public PricedCartBag Cart { get; set; }
        public string ErrorMessage { get; set; }
        public int? TransactionId { get; set; }
        public decimal Total { get; set; }
        /// <summary>One line per registration, e.g. "Riley Admin — Adventure Camp: Elementary Adventure · Jul 5–9, 2027".</summary>
        public List<string> ItemDescriptions { get; set; } = new List<string>();
        /// <summary>What stops the cart checking out as it is now (nothing was charged); <see cref="Cart"/> shows them on the lines.</summary>
        public List<string> Problems { get; set; } = new List<string>();
    }

    #endregion
}
