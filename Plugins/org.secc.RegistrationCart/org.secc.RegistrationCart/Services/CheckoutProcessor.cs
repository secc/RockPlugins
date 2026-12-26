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
using Rock.Financial;
using Rock.Model;
using Rock.Tasks;
using Rock.Web.Cache;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Domain.Pricing;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// Turns an open cart into money and registrations:
    ///   0. claims the cart (Open → Processing) with one conditional UPDATE, places seats and
    ///      checks everything that could stop the registrations saving (answers, signed
    ///      documents),
    ///   1. charges the gateway token once, for the cart's total or the part of it the shopper
    ///      chose to pay now (a deposit; <see cref="PaymentRules"/>),
    ///   2. saves the payment by itself: one FinancialTransaction (batched) with a detail line
    ///      per paying line item, so the money is in Rock whatever happens next,
    ///   3. in one transaction: creates one Rock Registration (+ registrant, fees, registrant
    ///      answers and signed document) per line item, ties each payment detail to its
    ///      registration, and closes the cart,
    ///   4. then, each step on its own: the signed documents' PDFs, the answers written to the
    ///      people, and what Rock does after a registration is saved.
    /// The cart row is the idempotency record: only the request that claims the cart can
    /// charge it, and the cart goes back to Open only when nothing was charged
    /// (<see cref="CheckoutRules.StatusAfterStop"/>). A checkout that stops in between is an
    /// unconfirmed checkout (<see cref="PendingCheckouts"/>) for staff to reopen or close.
    /// </summary>
    public class CheckoutProcessor
    {
        public class Result
        {
            public bool Success { get; set; }
            public bool AlreadyProcessed { get; set; }
            public bool IsDeclined { get; set; }
            /// <summary>The cart no longer matched what the shopper was shown; it was not charged and is open again.</summary>
            public bool CartChanged { get; set; }
            public string ErrorMessage { get; set; }
            public int? TransactionId { get; set; }
            public List<int> RegistrationIds { get; set; } = new List<int>();
            /// <summary>What was paid now (the whole cart, or a deposit).</summary>
            public decimal Total { get; set; }
            /// <summary>What the registrations still owe after this payment.</summary>
            public decimal BalanceDue { get; set; }
            public List<string> ItemDescriptions { get; set; } = new List<string>();
            /// <summary>Why the cart can't check out as it is (nothing was charged), by line.</summary>
            public List<CheckoutProblem> Problems { get; set; } = new List<CheckoutProblem>();
        }

        private readonly RockContext _rockContext;

        public CheckoutProcessor( RockContext rockContext )
        {
            _rockContext = rockContext;
        }

        /// <summary>Site root for links in the confirmation and notification emails (as Rock's RegistrationEntry passes it).</summary>
        public string AppRoot { get; set; }

        /// <summary>Theme root for the confirmation and notification emails.</summary>
        public string ThemeRoot { get; set; }

        /// <summary>
        /// Problems that stop this cart checking out. Empty = OK. Re-checks at checkout what held
        /// when each line was added: the instance and its template are active and shown in the
        /// cart, registration is open, the instance has an account, each line's extras are still
        /// offered, and its answers are complete for where it is placed (a camper who came off the
        /// wait list owes the answers wait-listed registrants skip) and are ones Rock will save, and
        /// each line's discount code can still be used.
        /// Place the cart's seats (<see cref="SeatPlanner"/>) first.
        /// </summary>
        public List<CheckoutProblem> Validate( Cart cart )
        {
            var problems = new List<CheckoutProblem>();
            if ( cart == null || cart.LineItems.Count == 0 )
            {
                problems.Add( new CheckoutProblem( "The cart is empty." ) );
                return problems;
            }

            var now = RockDateTime.Now;
            var instanceIds = cart.LineItems.Select( l => l.RegistrationInstanceId ).Distinct().ToList();
            var priced = CartPricing.Price( cart );

            var instances = new RegistrationInstanceService( _rockContext ).Queryable()
                .Include( i => i.RegistrationTemplate )
                .Where( i => instanceIds.Contains( i.Id ) )
                .ToDictionary( i => i.Id );
            var templateIds = instances.Values.Select( i => i.RegistrationTemplateId ).Distinct().ToList();
            var templateVisibility = new TemplateSettingService( _rockContext ).Queryable()
                .Where( s => templateIds.Contains( s.RegistrationTemplateId ) )
                .ToDictionary( s => s.RegistrationTemplateId, s => s.IsVisible );
            var hiddenTemplateIds = templateIds
                .Where( id => !( templateVisibility.TryGetValue( id, out var isVisible ) ? isVisible : CartSettings.DefaultVisibility ) )
                .ToList();
            var hiddenInstanceIds = new InstanceSettingService( _rockContext ).Queryable()
                .Where( s => instanceIds.Contains( s.RegistrationInstanceId ) && !s.IsVisible )
                .Select( s => s.RegistrationInstanceId )
                .ToList();

            foreach ( var instanceId in instanceIds )
            {
                var lineIds = cart.LineItems.Where( l => l.RegistrationInstanceId == instanceId ).Select( l => l.Id ).ToList();
                string problem = null;
                if ( !instances.TryGetValue( instanceId, out var instance ) )
                {
                    var name = cart.LineItems.First( l => l.RegistrationInstanceId == instanceId ).RegistrationInstance?.Name;
                    problem = $"\"{name}\" no longer exists in Rock.";
                }
                else if ( !instance.IsActive || !instance.RegistrationTemplate.IsActive )
                {
                    problem = $"\"{instance.Name}\" is no longer active.";
                }
                else if ( hiddenTemplateIds.Contains( instance.RegistrationTemplateId ) || hiddenInstanceIds.Contains( instance.Id ) )
                {
                    problem = $"\"{instance.Name}\" is no longer offered here.";
                }
                else if ( !CheckoutRules.IsWindowOpen( instance.StartDateTime, instance.EndDateTime, now ) )
                {
                    problem = instance.StartDateTime > now
                        ? $"Registration for \"{instance.Name}\" hasn't opened yet."
                        : $"Registration for \"{instance.Name}\" has closed.";
                }
                else if ( instance.AccountId == null && lineIds.Any( id => priced.Lines.Any( l => l.LineItemId == id && l.LineTotal - priced.DiscountFor( id ) > 0m ) ) )
                {
                    // Only something to pay needs an account (free events often have none).
                    problem = $"Registration instance \"{instance.Name}\" has no financial account. An administrator must set one in Rock.";
                }

                if ( problem != null )
                {
                    problems.Add( new CheckoutProblem( problem, lineIds ) );
                }
            }

            // Extras staff deleted or turned off since they were added: the line must be edited.
            var feeItemIds = cart.LineItems.SelectMany( l => l.AddOns ).Select( a => a.RegistrationTemplateFeeItemId ).Distinct().ToList();
            var offeredFeeItemIds = new RegistrationTemplateFeeItemService( _rockContext ).Queryable()
                .Where( i => feeItemIds.Contains( i.Id ) && i.IsActive && i.RegistrationTemplateFee.IsActive )
                .Select( i => i.Id )
                .ToList();
            foreach ( var line in cart.LineItems )
            {
                foreach ( var addOn in line.AddOns.Where( a => !offeredFeeItemIds.Contains( a.RegistrationTemplateFeeItemId ) ) )
                {
                    problems.Add( new CheckoutProblem( $"\"{addOn.SnapshotName}\" is no longer offered for {line.CartRegistrant?.DisplayName ?? "a camper"}. Please edit the registration.", new[] { line.Id } ) );
                }
            }

            // Extras with a Maximum Usage in Rock: the cart's campers can't take more than are left.
            var feeItemsRemaining = new FeeItemUsage( _rockContext ).Remaining( instances.Values, cart.Id );
            foreach ( var instanceLines in cart.LineItems.Where( l => feeItemsRemaining.ContainsKey( l.RegistrationInstanceId ) ).GroupBy( l => l.RegistrationInstanceId ) )
            {
                foreach ( var item in feeItemsRemaining[instanceLines.Key] )
                {
                    // Wait-listed campers get no fees at checkout, so they take none of what's left.
                    var holding = instanceLines.Where( l => !l.IsWaitList && l.AddOns.Any( a => a.RegistrationTemplateFeeItemId == item.Key ) ).ToList();
                    if ( holding.Count <= item.Value )
                    {
                        continue;
                    }

                    var name = holding[0].AddOns.First( a => a.RegistrationTemplateFeeItemId == item.Key ).SnapshotName;
                    problems.Add( new CheckoutProblem( item.Value == 0
                        ? $"\"{name}\" is sold out. Please edit the registration."
                        : $"Only {item.Value} \"{name}\" left, but your cart has {holding.Count}. Please edit a registration.",
                        holding.Select( l => l.Id ) ) );
                }
            }

            // Each line's discount code, checked again as when it was applied: the template still
            // has it, it's within its dates, and its Maximum Usage holds with what has registered
            // since and the cart's earlier lines that use it.
            var templateDiscounts = new TemplateDiscounts( _rockContext );
            var checkedLines = new List<CartLineItem>();
            foreach ( var line in cart.LineItems.OrderBy( l => l.Id ) )
            {
                if ( line.TemplateDiscountCode.IsNotNullOrWhiteSpace() && instances.TryGetValue( line.RegistrationInstanceId, out var instance ) )
                {
                    var problem = templateDiscounts.Check( instance.RegistrationTemplate, instance.Id, line.TemplateDiscountCode, checkedLines, cart.Id, out _ );
                    if ( problem != null )
                    {
                        problems.Add( new CheckoutProblem( $"{Possessive( line.CartRegistrant?.FirstName )} registration for \"{instance.Name}\": {problem} Please edit the registration.", new[] { line.Id } ) );
                    }
                }

                checkedLines.Add( line );
            }

            // Each camper's answers, for where they are placed now, and the document they signed
            // for them.
            var signatures = new RegistrationSignatures( _rockContext );
            var forms = new RegistrationForms( _rockContext );
            var catalog = new CatalogService( _rockContext );
            var personAliasService = new PersonAliasService( _rockContext );
            var camperOptions = new HashSet<string>();

            // Who the payer may register now (themselves and their family), as when a line is
            // added: a camper who has left the family since can't be registered by them.
            var payerPersonId = personAliasService.GetPersonId( cart.OwnerPersonAliasId );
            var familyPersonIds = payerPersonId.HasValue
                ? new HashSet<int>( new PersonService( _rockContext ).GetFamilyMembers( payerPersonId.Value, true ).Select( m => m.PersonId ) )
                : new HashSet<int>();
            foreach ( var line in cart.LineItems.OrderBy( l => l.Id ) )
            {
                if ( !instances.TryGetValue( line.RegistrationInstanceId, out var instance ) || line.CartRegistrant == null )
                {
                    continue;
                }

                var person = personAliasService.GetPerson( line.CartRegistrant.PersonAliasId );
                if ( person != null && person.Id != payerPersonId && !familyPersonIds.Contains( person.Id ) )
                {
                    problems.Add( new CheckoutProblem( $"{line.CartRegistrant.DisplayName} is no longer in your family, so you can't register them. Please remove the registration.", new[] { line.Id } ) );
                    continue;
                }

                var duplicate = person != null ? CartManager.DuplicateRegistration( _rockContext, person.Id, instance.Id, instance.Name, line.CartRegistrant.DisplayName, cart.Id ) : null;

                // The same camper twice for one option in this cart (two adds at the same moment
                // can get past the check made when a line is added).
                if ( duplicate == null && person != null && !camperOptions.Add( person.Id + "|" + instance.Id ) )
                {
                    duplicate = $"{line.CartRegistrant.DisplayName} is in your cart twice for {instance.Name}. Please remove one.";
                }

                if ( duplicate != null )
                {
                    problems.Add( new CheckoutProblem( duplicate, new[] { line.Id } ) );
                    continue;
                }

                var answers = RegistrationForms.FromJson( line.FieldValuesJson );
                var answerProblems = forms.CheckAnswers( instance.RegistrationTemplate, person, catalog.GetLinkedGroupId( instance.Id ), answers, line.IsWaitList );
                if ( answerProblems.Any() )
                {
                    problems.Add( new CheckoutProblem( $"Please finish {Possessive( line.CartRegistrant.FirstName )} form for \"{instance.Name}\": {string.Join( " ", answerProblems )}", new[] { line.Id } ) );
                }
                else if ( signatures.RequiredDocument( instance.RegistrationTemplate ) != null
                    && !signatures.IsUsable( instance.RegistrationTemplate, person, line.SignatureData, instance.Id, answers ) )
                {
                    problems.Add( new CheckoutProblem( $"{Possessive( line.CartRegistrant.FirstName )} document for \"{instance.Name}\" needs to be signed again. Please edit the registration.", new[] { line.Id } ) );
                }
            }

            return problems;
        }

        /// <summary>
        /// Checks out the cart with id <paramref name="cartId"/>. The cart must not already be
        /// loaded in this processor's RockContext: it is read only after it has been claimed, so
        /// what gets charged and registered is what the cart held at that moment.
        /// </summary>
        /// <param name="expectedTotal">The total the shopper was shown. If the claimed cart prices
        /// to anything else, nothing is charged and the cart opens again.</param>
        /// <param name="amountToPay">What the shopper chose to pay now, when less than the total (a
        /// deposit); null pays the total. Refused when it is under the cart's minimum
        /// (<see cref="PaymentRules.MinimumDue"/>) or over its total.</param>
        /// <param name="expectedAllocation">The split shown for a partial payment. Never used to set the charge.</param>
        public Result Process( int cartId, decimal expectedTotal, decimal? amountToPay, IReadOnlyDictionary<int, decimal> expectedAllocation,
            Person payer, FinancialGateway financialGateway, string gatewayToken, string batchNamePrefix )
        {
            if ( _rockContext.ChangeTracker.Entries<Cart>().Any( e => e.Entity.Id == cartId ) )
            {
                throw new InvalidOperationException( "The cart must be read after it is claimed, but it is already loaded in this RockContext." );
            }

            var result = new Result();
            var claimed = false;
            DateTime? claimedAt = null;
            Cart cart;
            PricedCart priced;
            decimal amount;
            IReadOnlyDictionary<int, decimal> allocation;
            IGatewayComponent gateway = null;
            ReferencePaymentInfo paymentInfo = null;
            Dictionary<int, RegistrationSignatures.PreparedDocument> documents;

            // Nothing below can have charged the card until the gateway call, so any failure
            // here hands a claimed cart back.
            try
            {
                // Lock the cart's instances while claiming and validating, so two checkouts
                // can't both count the same last seat. The lock is short: once this cart is
                // Processing, every later check counts its lines as taken, so it isn't held
                // through the gateway call.
                var lockedInstanceIds = new CartLineItemService( _rockContext ).Queryable()
                    .Where( l => l.CartId == cartId )
                    .Select( l => l.RegistrationInstanceId )
                    .Distinct()
                    .ToList();

                using ( var seatLock = SeatLock.Acquire( _rockContext, lockedInstanceIds ) )
                {
                    if ( seatLock == null )
                    {
                        result.ErrorMessage = "Checkout is busy right now. Please try again in a moment.";
                        return result;
                    }

                    // ---- 0. Claim ----------------------------------------------------
                    // Two requests (two tabs, a retry after a timeout) can both get here with
                    // the same open cart. Only the one that moves it Open → Processing may go
                    // on to charge.
                    if ( !TryClaim( cartId ) )
                    {
                        return ClaimLost( cartId );
                    }

                    claimed = true;
                    cart = CartManager.CartGraph( new CartService( _rockContext ).Queryable() ).FirstOrDefault( c => c.Id == cartId );
                    if ( cart == null )
                    {
                        result.ErrorMessage = CartUnavailableMessage;
                        return result;
                    }

                    // The claim's stamp: the cart row isn't written again until the payment is sent.
                    claimedAt = cart.ModifiedDateTime;

                    if ( !cart.LineItems.Any() )
                    {
                        result.CartChanged = true;
                        return Stop( cart, ChargeOutcome.NotAttempted, result, "Your cart is empty." );
                    }

                    // A line for another instance was added after the lock was taken.
                    if ( cart.LineItems.Any( l => !lockedInstanceIds.Contains( l.RegistrationInstanceId ) ) )
                    {
                        result.CartChanged = true;
                        return Stop( cart, ChargeOutcome.NotAttempted, result, "Your cart changed while checking out. Please review it and try again." );
                    }

                    // Seats first: where a camper is placed decides which answers they owe.
                    var seats = new SeatPlanner( _rockContext ).Place( cart );
                    var problems = seats.Problems.Concat( Validate( cart ) ).ToList();
                    if ( problems.Any() )
                    {
                        // Stop saves the new placement; the page shows the cart as it is now.
                        result.Problems = problems;
                        result.CartChanged = seats.Changes.Any();
                        return Stop( cart, ChargeOutcome.NotAttempted, result, string.Join( " ", problems.Select( p => p.Message ).Distinct() ) );
                    }

                    // A camper moved onto or off the wait list, so the total changed: save the new
                    // placement (Stop saves) and have the shopper confirm the new total.
                    if ( seats.Changes.Any() )
                    {
                        result.CartChanged = true;
                        return Stop( cart, ChargeOutcome.NotAttempted, result,
                            string.Join( " ", seats.Changes ) + $" Your total is now {CartPricing.Price( cart ).Total.FormatAsCurrency()}. Please review it and pay again." );
                    }
                }

                priced = CartPricing.Price( cart );

                // Charge only the amount the shopper agreed to. The cart can change after the
                // page loaded (edits in another tab, a discount code that has since expired).
                if ( !CheckoutRules.TotalMatches( expectedTotal, priced.Total ) )
                {
                    result.CartChanged = true;
                    return Stop( cart, ChargeOutcome.NotAttempted, result,
                        $"Your cart changed since this page loaded. The total is now {priced.Total.FormatAsCurrency()}. Please review it and try again.",
                        $"Cart changed: shopper was shown {expectedTotal:0.00}, cart priced to {priced.Total:0.00}." );
                }

                // What is paid now: the total, or the part of it the shopper chose (a deposit),
                // which each registration's minimum initial payment in Rock must allow. The terms
                // are read now, so a minimum staff raised since the page loaded is honoured.
                var payments = new CartPayments( _rockContext ).Lines( cart, priced );
                amount = amountToPay.HasValue ? PaymentRules.Cents( amountToPay.Value ) : priced.Total;
                if ( !PaymentRules.IsAllowed( amount, payments, priced.Total ) )
                {
                    result.CartChanged = true;
                    var minimumDue = PaymentRules.MinimumDue( payments );
                    return Stop( cart, ChargeOutcome.NotAttempted, result,
                        minimumDue < priced.Total
                            ? $"The amount to pay now must be between {minimumDue.FormatAsCurrency()} and {priced.Total.FormatAsCurrency()}. Please review it and try again."
                            : $"This cart must be paid in full ({priced.Total.FormatAsCurrency()}). Please review it and try again.",
                        $"Amount refused: shopper asked to pay {amount:0.00}; minimum {minimumDue:0.00}, total {priced.Total:0.00}." );
                }

                allocation = PaymentRules.Allocate( amount, payments );
                // Dates or minimums can change the split without changing the total or making the
                // amount invalid. Never redirect a payment without showing the family the new split.
                if ( amount < priced.Total && !PaymentRules.MatchesAllocation( expectedAllocation, allocation ) )
                {
                    result.CartChanged = true;
                    return Stop( cart, ChargeOutcome.NotAttempted, result,
                        "How your payment is split between registrations has changed. Please review it and try again." );
                }

                result.Total = amount;
                result.BalanceDue = priced.Total - amount;

                // The signed documents, rendered and checked now: once the card is charged the
                // registrations must save, so nothing that can fail (the document's Lava, a value
                // Rock refuses) is left until after the charge.
                documents = PrepareDocuments( cart, payer );
                var documentProblems = documents
                    .Where( d => d.Value?.Error != null )
                    .Select( d => new CheckoutProblem( $"{Possessive( cart.LineItems.First( l => l.Id == d.Key ).CartRegistrant?.FirstName )} signed document: {d.Value.Error} Please edit the registration.", new[] { d.Key } ) )
                    .ToList();
                if ( documentProblems.Any() )
                {
                    result.Problems = documentProblems;
                    return Stop( cart, ChargeOutcome.NotAttempted, result, string.Join( " ", documentProblems.Select( p => p.Message ) ) );
                }

                var dateTexts = new CatalogService( _rockContext ).GetEventDateTexts( cart.LineItems.Select( l => l.RegistrationInstanceId ) );
                var lineInstance = cart.LineItems.ToDictionary( l => l.Id, l => l.RegistrationInstanceId );
                result.ItemDescriptions = priced.Lines.Select( l =>
                {
                    var date = lineInstance.TryGetValue( l.LineItemId, out var iid ) && dateTexts.TryGetValue( iid, out var dt ) && dt.IsNotNullOrWhiteSpace() ? " · " + dt : "";
                    return $"{l.RegistrantName} — {l.OfferingTitle}: {l.VariantName}{date}{( l.IsWaitList ? " (wait list)" : "" )}";
                } ).ToList();

                if ( amount > 0m )
                {
                    if ( financialGateway == null )
                    {
                        return Stop( cart, ChargeOutcome.NotAttempted, result, "No payment gateway is configured on the checkout block." );
                    }

                    if ( gatewayToken.IsNullOrWhiteSpace() )
                    {
                        return Stop( cart, ChargeOutcome.NotAttempted, result, "The payment form did not return a payment token. Please try again." );
                    }

                    gateway = financialGateway.GetGatewayComponent() as IGatewayComponent;
                    if ( gateway == null )
                    {
                        return Stop( cart, ChargeOutcome.NotAttempted, result, "The configured payment gateway is not available." );
                    }

                    paymentInfo = new ReferencePaymentInfo
                    {
                        ReferenceNumber = gatewayToken,
                        Amount = amount,
                        Description = Summary( priced ),
                        FirstName = payer.FirstName,
                        LastName = payer.LastName,
                        Email = payer.Email,
                        TransactionTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.TRANSACTION_TYPE_EVENT_REGISTRATION.AsGuid() )
                    };
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( new Exception( $"Registration Cart: checkout of cart {cartId} failed before the payment was taken.", ex ) );
                if ( claimed )
                {
                    StopOnFreshContext( cartId, ChargeOutcome.NotAttempted, "Checkout failed before payment: " + ex.Message );
                }

                result.ErrorMessage = "Something went wrong. You have not been charged. Please try again.";
                return result;
            }

            // ---- 1. Charge -------------------------------------------------------
            FinancialTransaction transaction = null;
            if ( amount > 0m )
            {
                // What staff look up at the gateway if the outcome stays unknown: a deposit is
                // less than the cart's total.
                var sentText = $"Sent {amount.FormatAsCurrency()} to the gateway";

                // The customer record an Obsidian-hosted gateway wants before a tokenized charge.
                // It charges nothing, so whatever goes wrong here hands the cart back.
                try
                {
                    var accountError = CreateCustomerAccount( gateway, financialGateway, paymentInfo );
                    if ( accountError != null )
                    {
                        result.IsDeclined = true;
                        return Stop( cart, ChargeOutcome.Declined, result, accountError );
                    }

                    // From here the card may be charged. Say so on the cart first: a cart left
                    // Processing without this never reached the gateway and can simply reopen.
                    // Only while this request still holds the claim: one that stalled long enough
                    // for the maintenance job to reopen the cart must not charge it, because
                    // another request may have claimed it since. The cart is no longer this
                    // request's, so it is left as it is.
                    if ( !TryMarkPaymentSent( cart, claimedAt, sentText ) )
                    {
                        ExceptionLogService.LogException( new Exception( $"Registration Cart: checkout of cart {cartId} lost its claim before the payment was sent (it stalled and the cart was reopened); nothing was charged." ) );
                        result.ErrorMessage = "Your checkout took too long and was reset. You have not been charged. Please reload the page and try again.";
                        return result;
                    }
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( new Exception( $"Registration Cart: checkout of cart {cartId} failed before the payment was sent to the gateway.", ex ) );
                    StopOnFreshContext( cartId, ChargeOutcome.NotAttempted, "Checkout failed before the payment was sent: " + ex.Message );
                    result.ErrorMessage = "We couldn't reach the payment processor. You have not been charged. Please try again.";
                    return result;
                }

                string errorMessage;
                try
                {
                    transaction = gateway.Charge( financialGateway, paymentInfo, out errorMessage );
                }
                catch ( Exception ex )
                {
                    // No answer from the gateway, so the card may have been charged. The cart
                    // stays claimed so a retry can't charge it again before someone checks.
                    ExceptionLogService.LogException( new Exception( $"Registration Cart: the gateway charge for cart {cart.Id} failed without an answer; the payment outcome is unknown.", ex ) );
                    return Stop( cart, ChargeOutcome.Unknown, result, PaymentUnconfirmedMessage, $"Payment outcome unknown. {sentText}, which failed without an answer: {ex.Message}" );
                }

                var outcome = CheckoutRules.OutcomeOfCharge( transaction != null, errorMessage );
                if ( outcome == ChargeOutcome.Unknown )
                {
                    // Neither a payment nor a reason (some gateways answer a timeout or an
                    // unreadable response this way), or a payment that came with a message:
                    // either way the card may have been charged.
                    var answer = transaction == null
                        ? "it returned neither a payment nor an error"
                        : $"it returned payment {transaction.TransactionCode} with the message \"{errorMessage}\"";
                    ExceptionLogService.LogException( new Exception( $"Registration Cart: {sentText} for cart {cart.Id}; {answer}. The payment outcome is unknown." ) );
                    return Stop( cart, ChargeOutcome.Unknown, result, PaymentUnconfirmedMessage, $"Payment outcome unknown. {sentText}; {answer}." );
                }

                if ( outcome == ChargeOutcome.Declined )
                {
                    result.IsDeclined = true;
                    return Stop( cart, ChargeOutcome.Declined, result, errorMessage );
                }
            }

            // ---- 2. The payment's record -------------------------------------------
            // Saved by itself as soon as the card is charged, so whatever happens to the
            // registrations the money has its transaction (and batch) in Rock for finance to
            // find, refund or reconcile. Once money has been taken the cart must also close
            // whatever happens: a retry must never charge twice.
            var paymentDetails = new Dictionary<int, FinancialTransactionDetail>();
            if ( transaction != null )
            {
                try
                {
                    _rockContext.WrapTransaction( () =>
                    {
                        paymentDetails = SavePayment( transaction, cart, payer, priced, allocation, financialGateway, gateway, paymentInfo, batchNamePrefix );
                        cart.FinancialTransactionId = transaction.Id;
                        _rockContext.SaveChanges();
                    } );

                    result.TransactionId = transaction.Id;
                }
                catch ( Exception ex )
                {
                    ExceptionLogService.LogException( new Exception( $"Registration Cart: payment {transaction.TransactionCode} succeeded for cart {cart.Id} but its record could not be saved in Rock.", ex ) );
                    StopOnFreshContext( cart.Id, ChargeOutcome.Charged, $"Payment {transaction.TransactionCode} ({amount:0.00}) succeeded but neither its record nor the registrations could be saved: {ex.Message}" );
                    result.ErrorMessage = PaidButNotRegisteredMessage;
                    return result;
                }
            }

            // ---- 3. Registrations, close cart --------------------------------------
            try
            {
                _rockContext.WrapTransaction( () =>
                {
                    var registrationIds = CreateRegistrations( cart, payer, priced, documents );
                    result.RegistrationIds = registrationIds.Values.ToList();

                    // Each payment detail now belongs to its line's registration (Rock reads a
                    // registration's payments from these).
                    var registrationEntityTypeId = EntityTypeCache.Get<Registration>().Id;
                    foreach ( var detail in paymentDetails )
                    {
                        detail.Value.EntityTypeId = registrationEntityTypeId;
                        detail.Value.EntityId = registrationIds[detail.Key];
                    }

                    cart.Status = CartStatus.CheckedOut;
                    cart.CheckedOutDateTime = RockDateTime.Now;
                    cart.LastCheckoutError = null;
                    _rockContext.SaveChanges();
                } );

                result.Success = true;
            }
            catch ( Exception ex )
            {
                var outcome = transaction != null ? ChargeOutcome.Charged : ChargeOutcome.NotAttempted;
                ExceptionLogService.LogException( new Exception( transaction != null
                    ? $"Registration Cart: payment {transaction.TransactionCode} (transaction {transaction.Id}) succeeded for cart {cart.Id} but registration creation failed."
                    : $"Registration Cart: registration creation failed for cart {cart.Id}; nothing was charged.", ex ) );

                // A charged cart closes with the error kept, and its payment is in Rock, so staff
                // can refund it or register the campers; a cart that cost nothing opens again.
                StopOnFreshContext( cart.Id, outcome, ( transaction != null
                    ? $"Payment {transaction.TransactionCode} for {amount.FormatAsCurrency()} (transaction {transaction.Id}) succeeded but registrations could not be created: "
                    : "Registrations could not be created (nothing was charged): " ) + ex.Message );

                result.ErrorMessage = transaction != null
                    ? PaidButNotRegisteredMessage
                    : "We could not create your registrations. You have not been charged. Please try again or contact the office.";
                return result;
            }

            // ---- 4. Documents' PDFs, the people's answers, what Rock does after saving ----
            var lines = cart.LineItems
                .Where( l => l.RegistrationId.HasValue )
                .ToDictionary( l => l.RegistrationId.Value );
            RunPostSave( result.RegistrationIds, payer, lines );

            return result;
        }

        /// <summary>
        /// Once the registrations are committed, for each one: makes its signed documents' PDFs
        /// (and sends the completion email that carries them), writes the person's answers, then
        /// does what Rock's own RegistrationEntry block does after saving a new registration:
        /// registrar history and notes, places registrants (not wait-listed) in the instance's
        /// linked group, queues the confirmation email and the staff notification, and launches
        /// the template's registrant workflow and the template and instance registration
        /// workflows. Each step runs on its own context and a failure is logged, never thrown: the
        /// registrations and the payment stand, and one step failing doesn't skip the others.
        /// </summary>
        private void RunPostSave( IEnumerable<int> registrationIds, Person payer, IDictionary<int, CartLineItem> linesByRegistration )
        {
            foreach ( var registrationId in registrationIds )
            {
                var line = linesByRegistration.GetValueOrNull( registrationId );
                var answers = RegistrationForms.FromJson( line?.FieldValuesJson );

                // The documents were saved with the registration; the maintenance job retries a PDF that fails here.
                PostSaveStep( registrationId, "the signed document's PDF", ( rockContext, registration, settings ) =>
                {
                    var signatures = new RegistrationSignatures( rockContext );
                    foreach ( var documentId in registration.Registrants.Where( r => r.SignatureDocumentId.HasValue ).Select( r => r.SignatureDocumentId.Value ).Distinct().ToList() )
                    {
                        signatures.Complete( documentId );
                    }
                } );

                // The answers stay on the cart line, so support can apply them by hand if this fails.
                PostSaveStep( registrationId, "writing the answers to the person", ( rockContext, registration, settings ) =>
                {
                    var forms = new RegistrationForms( rockContext );
                    foreach ( var registrant in registration.Registrants.Where( r => r.PersonAlias?.Person != null ) )
                    {
                        forms.ApplyToPerson( registration.RegistrationInstance.RegistrationTemplate, registrant.PersonAlias.Person, answers );
                    }
                } );

                PostSaveStep( registrationId, "the registrar's notes and history", ( rockContext, registration, settings ) =>
                    registration.SavePersonNotesAndHistory( payer, payer.PrimaryAliasId, new List<int>() ) );

                PostSaveStep( registrationId, "placing the registrants in the group", ( rockContext, registration, settings ) =>
                    AddRegistrantsToGroup( rockContext, settings, registration, answers ) );

                PostSaveStep( registrationId, "the confirmation email", ( rockContext, registration, settings ) =>
                    new ProcessSendRegistrationConfirmation.Message { RegistrationId = registration.Id, AppRoot = AppRoot, ThemeRoot = ThemeRoot }.Send() );

                PostSaveStep( registrationId, "the staff notification", ( rockContext, registration, settings ) =>
                    new ProcessSendRegistrationNotification.Message { RegistrationId = registration.Id, AppRoot = AppRoot, ThemeRoot = ThemeRoot }.Send() );

                PostSaveStep( registrationId, "the registrant workflow", ( rockContext, registration, settings ) =>
                {
                    foreach ( var registrant in registration.Registrants.Where( r => r.PersonAlias?.Person != null ) )
                    {
                        var parameters = new Dictionary<string, string>
                        {
                            { "RegistrationId", registration.Id.ToString() },
                            { "RegistrationRegistrantId", registrant.Id.ToString() }
                        };
                        registrant.LaunchWorkflow( settings.RegistrantWorkflowTypeId, registration.ToString(), parameters, null );
                    }
                } );

                // Each registration workflow on its own (e.g. financial assistance review), so one failing doesn't stop the next.
                PostSaveStep( registrationId, "the registration workflows", ( rockContext, registration, settings ) =>
                {
                    foreach ( var workflowTypeId in settings.WorkflowTypeIds )
                    {
                        try
                        {
                            registration.LaunchWorkflow( workflowTypeId, registration.ToString(), null, null );
                        }
                        catch ( Exception ex )
                        {
                            ExceptionLogService.LogException( new Exception( $"Registration Cart: registration workflow type {workflowTypeId} failed to launch for registration {registration.Id}.", ex ) );
                        }
                    }
                } );
            }
        }

        /// <summary>
        /// One post-save step for one registration, read fresh on its own context so a failure
        /// (logged with the registration) can't stop the steps after it or leave half-saved
        /// changes for them to trip over.
        /// </summary>
        private static void PostSaveStep( int registrationId, string step, Action<RockContext, Registration, RegistrationSettings> action )
        {
            try
            {
                using ( var rockContext = new RockContext() )
                {
                    var registration = new RegistrationService( rockContext ).Queryable()
                        .Include( r => r.RegistrationInstance.RegistrationTemplate )
                        .Include( r => r.Registrants.Select( rr => rr.PersonAlias.Person ) )
                        .FirstOrDefault( r => r.Id == registrationId );
                    if ( registration == null )
                    {
                        return;
                    }

                    action( rockContext, registration, new RegistrationSettings( registration.RegistrationInstance.RegistrationTemplate, registration.RegistrationInstance ) );
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( new Exception( $"Registration Cart: {step} failed for registration {registrationId}. The registration and payment stand.", ex ) );
            }
        }

        /// <summary>
        /// Puts the registration's registrants who aren't on the wait list into its group, the way
        /// Rock's RegistrationEntry does: an existing member gets the template's member status,
        /// a new one also the template's role (or the group type's default role).
        /// </summary>
        private static void AddRegistrantsToGroup( RockContext rockContext, RegistrationSettings settings, Registration registration, Dictionary<Guid, object> answers )
        {
            if ( !registration.GroupId.HasValue )
            {
                return;
            }

            var group = new GroupService( rockContext ).Get( registration.GroupId.Value );
            if ( group == null )
            {
                return;
            }

            var groupMemberService = new GroupMemberService( rockContext );
            foreach ( var registrant in registration.Registrants.Where( r => !r.OnWaitList && r.PersonAlias != null ) )
            {
                var personId = registrant.PersonAlias.PersonId;
                var groupMember = group.Members.FirstOrDefault( m => m.PersonId == personId );
                if ( groupMember == null )
                {
                    groupMember = new GroupMember
                    {
                        GroupId = group.Id,
                        PersonId = personId,
                        GroupMemberStatus = settings.GroupMemberStatus,
                        GroupRoleId = CatalogService.GroupRoleId( settings.GroupTypeId, settings.GroupMemberRoleId, group )
                    };
                    groupMemberService.Add( groupMember );
                }
                else
                {
                    groupMember.GroupMemberStatus = settings.GroupMemberStatus;
                }

                rockContext.SaveChanges();
                registrant.GroupMemberId = groupMember.Id;
                rockContext.SaveChanges();

                // The template's group member attribute answers.
                new RegistrationForms( rockContext ).ApplyToGroupMember( registration.RegistrationInstance.RegistrationTemplate, groupMember, answers );
            }
        }

        internal static string Possessive( string name ) =>
            name.IsNullOrWhiteSpace() ? "the camper's" : name.EndsWith( "s" ) ? name + "'" : name + "'s";

        private const string PaidButNotRegisteredMessage = "Your payment was received but we could not finish creating the registrations. Please contact the office — do not pay again.";
        private const string PaymentUnconfirmedMessage = "We couldn't confirm whether your payment went through. Please contact the office before trying again.";
        private const string CartUnavailableMessage = "Your cart is no longer available. Please reload the page.";

        /// <summary>
        /// Moves the cart Open → Processing in one conditional UPDATE. Only the request whose
        /// UPDATE changes the row gets true; a concurrent one sees zero rows affected.
        /// </summary>
        private bool TryClaim( int cartId )
        {
            // Set Value explicitly: new SqlParameter( name, 0 ) binds the constant 0 to the
            // SqlDbType overload, leaving the parameter typed but without a value.
            var rowsAffected = _rockContext.Database.ExecuteSqlCommand(
                "UPDATE [_org_secc_RegistrationCart_Cart] SET [Status] = @Processing, [ModifiedDateTime] = @Now WHERE [Id] = @CartId AND [Status] = @Open",
                new SqlParameter( "@Processing", SqlDbType.Int ) { Value = ( int ) CartStatus.Processing },
                new SqlParameter( "@Now", SqlDbType.DateTime ) { Value = RockDateTime.Now },
                new SqlParameter( "@CartId", SqlDbType.Int ) { Value = cartId },
                new SqlParameter( "@Open", SqlDbType.Int ) { Value = ( int ) CartStatus.Open } );

            return rowsAffected == 1;
        }

        /// <summary>
        /// Stamps the cart as sent to the gateway in one conditional UPDATE: only while it is
        /// still the claim this request made (Processing, not yet sent, and not written since
        /// <paramref name="claimedAt"/>, which a reopen and a second claim both change). False
        /// means the claim was lost and this request must not charge. <paramref name="sentText"/>
        /// (the amount) goes in the same UPDATE, so staff see it even if the request dies during
        /// the charge; it is cleared on success and replaced when the checkout stops or reopens.
        /// </summary>
        private bool TryMarkPaymentSent( Cart cart, DateTime? claimedAt, string sentText )
        {
            if ( claimedAt == null )
            {
                return false;
            }

            var rowsAffected = _rockContext.Database.ExecuteSqlCommand(
                "UPDATE [_org_secc_RegistrationCart_Cart] SET [PaymentSentDateTime] = @Now, [LastCheckoutError] = @SentText, [ModifiedDateTime] = @Now "
                    + "WHERE [Id] = @CartId AND [Status] = @Processing AND [PaymentSentDateTime] IS NULL AND [ModifiedDateTime] = @ClaimedAt",
                new SqlParameter( "@SentText", SqlDbType.NVarChar, 2000 ) { Value = sentText + "." },
                new SqlParameter( "@Now", SqlDbType.DateTime ) { Value = RockDateTime.Now },
                new SqlParameter( "@CartId", SqlDbType.Int ) { Value = cart.Id },
                new SqlParameter( "@Processing", SqlDbType.Int ) { Value = ( int ) CartStatus.Processing },
                new SqlParameter( "@ClaimedAt", SqlDbType.DateTime ) { Value = claimedAt.Value } );
            if ( rowsAffected != 1 )
            {
                return false;
            }

            // The tracked cart takes the row's new values (it has no changes of its own yet).
            _rockContext.Entry( cart ).Reload();
            return true;
        }

        /// <summary>Another request claimed the cart first: report what became of it.</summary>
        private Result ClaimLost( int cartId )
        {
            var result = new Result { AlreadyProcessed = true };
            var state = new CartService( _rockContext ).Queryable().AsNoTracking()
                .Where( c => c.Id == cartId )
                .Select( c => new
                {
                    c.Status,
                    c.FinancialTransactionId,
                    c.LastCheckoutError,
                    Total = c.FinancialTransaction.TransactionDetails.Sum( d => ( decimal? ) d.Amount )
                } )
                .FirstOrDefault();

            switch ( state?.Status )
            {
                case CartStatus.CheckedOut:
                    result.Success = state.LastCheckoutError.IsNullOrWhiteSpace();
                    result.TransactionId = state.FinancialTransactionId;
                    result.Total = state.Total ?? 0m;
                    if ( result.Success )
                    {
                        // Rebuild the original total from the checked-out cart's price snapshots.
                        var cart = CartManager.CartGraph( new CartService( _rockContext ).Queryable().AsNoTracking() )
                            .FirstOrDefault( c => c.Id == cartId );
                        result.BalanceDue = Math.Max( 0m, CartPricing.Price( cart ).Total - result.Total );
                        result.RegistrationIds = cart.LineItems.Where( l => l.RegistrationId.HasValue ).Select( l => l.RegistrationId.Value ).ToList();
                    }
                    result.ErrorMessage = result.Success ? null : PaidButNotRegisteredMessage;
                    break;

                case CartStatus.Processing:
                    result.ErrorMessage = "This checkout is already being processed in another window. Please wait a minute before trying again, and contact the office if you're unsure whether it went through.";
                    break;

                case CartStatus.Open:
                    // Claimed and handed back between our UPDATE and this read.
                    result.AlreadyProcessed = false;
                    result.ErrorMessage = "Your cart was busy. Please try again.";
                    break;

                default:
                    result.AlreadyProcessed = false;
                    result.ErrorMessage = CartUnavailableMessage;
                    break;
            }

            return result;
        }

        /// <summary>
        /// Ends a claimed checkout that did not finish: records the error and moves the cart to
        /// <see cref="CheckoutRules.StatusAfterStop"/> for <paramref name="outcome"/>.
        /// </summary>
        /// <param name="message">Shown to the shopper.</param>
        /// <param name="detail">Kept on the cart for support; defaults to <paramref name="message"/>.</param>
        private Result Stop( Cart cart, ChargeOutcome outcome, Result result, string message, string detail = null )
        {
            cart.Status = CheckoutRules.StatusAfterStop( outcome );
            cart.LastCheckoutError = ( detail ?? message ).Truncate( 2000 );
            if ( cart.Status == CartStatus.Open )
            {
                cart.PaymentSentDateTime = null;
            }

            try
            {
                _rockContext.SaveChanges();
            }
            catch ( Exception ex )
            {
                // The shopper still gets the answer (a decline, say) instead of a raw error. If
                // the cart can't be saved on a fresh context either it stays claimed, which is
                // safe: staff or the maintenance job deal with it.
                ExceptionLogService.LogException( new Exception( $"Registration Cart: cart {cart.Id} could not be saved when its checkout stopped ({outcome}).", ex ) );
                try
                {
                    StopOnFreshContext( cart.Id, outcome, detail ?? message );
                }
                catch ( Exception freshEx )
                {
                    ExceptionLogService.LogException( new Exception( $"Registration Cart: cart {cart.Id} is left claimed; its stopped checkout ({outcome}) could not be saved.", freshEx ) );
                }
            }

            result.ErrorMessage = message;
            return result;
        }

        /// <summary>
        /// <see cref="Stop"/> on a fresh RockContext, for failures that leave this processor's
        /// context holding half-saved changes.
        /// </summary>
        private static void StopOnFreshContext( int cartId, ChargeOutcome outcome, string detail )
        {
            using ( var fresh = new RockContext() )
            {
                var cart = new CartService( fresh ).Get( cartId );
                if ( cart == null )
                {
                    return;
                }

                cart.Status = CheckoutRules.StatusAfterStop( outcome );
                if ( cart.Status == CartStatus.CheckedOut )
                {
                    cart.CheckedOutDateTime = RockDateTime.Now;
                }
                else if ( cart.Status == CartStatus.Open )
                {
                    cart.PaymentSentDateTime = null;
                }

                cart.LastCheckoutError = detail.Truncate( 2000 );
                fresh.SaveChanges();
            }
        }

        private static string Summary( PricedCart priced ) =>
            $"Registration Cart registration — {priced.Lines.Count} item{( priced.Lines.Count == 1 ? "" : "s" )}";

        /// <summary>
        /// Mirrors Rock's own RegistrationEntry block: Obsidian-hosted gateways want a customer
        /// vault record before a tokenized charge. Returns the gateway's error, or null. Nothing
        /// is charged here. CreateCustomerAccount is a Rock-internal API (RK1000) with no public
        /// equivalent.
        /// </summary>
        private static string CreateCustomerAccount( IGatewayComponent gateway, FinancialGateway financialGateway, ReferencePaymentInfo paymentInfo )
        {
            if ( !( gateway is IObsidianHostedGatewayComponent obsidianGateway ) || paymentInfo.GatewayPersonIdentifier.IsNotNullOrWhiteSpace() )
            {
                return null;
            }

#pragma warning disable RK1000
            var customerToken = obsidianGateway.CreateCustomerAccount( financialGateway, paymentInfo, out var errorMessage );
#pragma warning restore RK1000
            if ( errorMessage.IsNotNullOrWhiteSpace() )
            {
                return errorMessage;
            }

            paymentInfo.GatewayPersonIdentifier = customerToken;
            return null;
        }

        /// <summary>
        /// Before the charge: each line's signed document, ready to save (by line item id; no
        /// entry when the template has none).
        /// </summary>
        private Dictionary<int, RegistrationSignatures.PreparedDocument> PrepareDocuments( Cart cart, Person payer )
        {
            var signatures = new RegistrationSignatures( _rockContext );
            var personAliasService = new PersonAliasService( _rockContext );
            var documents = new Dictionary<int, RegistrationSignatures.PreparedDocument>();
            foreach ( var line in cart.LineItems )
            {
                var person = personAliasService.GetPerson( line.CartRegistrant.PersonAliasId );
                var prepared = signatures.Prepare( line.RegistrationInstance, payer, person, line.SignatureData, RegistrationForms.FromJson( line.FieldValuesJson ) );
                if ( prepared != null )
                {
                    documents[line.Id] = prepared;
                }
            }

            return documents;
        }

        /// <summary>
        /// Creates one Registration per line item, with its registrant, fees, registrant answers and
        /// signed document. Returns line item id → registration id.
        /// </summary>
        private Dictionary<int, int> CreateRegistrations( Cart cart, Person payer, PricedCart priced, Dictionary<int, RegistrationSignatures.PreparedDocument> documents )
        {
            var registrationService = new RegistrationService( _rockContext );
            var instanceService = new RegistrationInstanceService( _rockContext );
            var feeItemService = new RegistrationTemplateFeeItemService( _rockContext );
            var forms = new RegistrationForms( _rockContext );
            var signatures = new RegistrationSignatures( _rockContext );
            var map = new Dictionary<int, int>();

            foreach ( var line in cart.LineItems )
            {
                var instance = instanceService.Get( line.RegistrationInstanceId );

                var registration = new Registration
                {
                    RegistrationInstanceId = instance.Id,
                    PersonAliasId = payer.PrimaryAliasId,
                    FirstName = payer.NickName.IsNotNullOrWhiteSpace() ? payer.NickName : payer.FirstName,
                    LastName = payer.LastName,
                    ConfirmationEmail = payer.Email,
                    // The line's one code, and what it took off (Rock subtracts DiscountAmount from
                    // the registrant's cost + fees, so the balance matches the charge). The code is
                    // recorded even when it took nothing off, so it counts toward its Maximum Usage.
                    DiscountCode = line.TemplateDiscountCode.IsNotNullOrWhiteSpace() ? line.TemplateDiscountCode.Trim() : null,
                    DiscountAmount = priced.DiscountFor( line.Id ),
                    DiscountPercentage = 0m,
                    GroupId = new CatalogService( _rockContext ).GetLinkedGroupId( instance.Id ),
                    IsTemporary = false
                };

                // A wait-listed line owes nothing now, but its code stays on the registration, with
                // the template's terms, for Rock to apply once a seat opens.
                if ( line.IsWaitList && line.TemplateDiscountCode.IsNotNullOrWhiteSpace() )
                {
                    registration.DiscountCode = line.TemplateDiscountCode;
                    registration.DiscountAmount = line.TemplateDiscountAmount;
                    registration.DiscountPercentage = line.TemplateDiscountPercentage;
                }

                registrationService.Add( registration );

                var registrant = new RegistrationRegistrant
                {
                    PersonAliasId = line.CartRegistrant.PersonAliasId,
                    OnWaitList = line.IsWaitList,
                    Cost = line.SnapshotBasePrice
                };
                registration.Registrants.Add( registrant );

                // As Rock's RegistrationEntry: a wait-listed registrant gets no fees (so they don't
                // use up a limited fee item); they choose and pay for them when they come off the list.
                foreach ( var addOn in line.IsWaitList ? Enumerable.Empty<CartLineItemAddOn>() : line.AddOns )
                {
                    var feeItem = feeItemService.Get( addOn.RegistrationTemplateFeeItemId );
                    if ( feeItem == null || !feeItem.RegistrationTemplateFeeId.HasValue )
                    {
                        // Validate refuses a deleted fee item; should one go between that check and
                        // here, keep the charge on the registrant rather than lose it.
                        registrant.Cost += addOn.SnapshotPrice;
                        continue;
                    }

                    registrant.Fees.Add( new RegistrationRegistrantFee
                    {
                        RegistrationTemplateFeeId = feeItem.RegistrationTemplateFeeId.Value,
                        RegistrationTemplateFeeItemId = feeItem.Id,
                        Quantity = 1,
                        Cost = addOn.SnapshotPrice,
                        Option = feeItem.Name
                    } );
                }

                _rockContext.SaveChanges();

                // The registrant's own answers and signed document stand with the registration. The
                // person's answers are written after commit (group member answers once they are in
                // the group).
                forms.ApplyToRegistrant( instance.RegistrationTemplate, registrant, RegistrationForms.FromJson( line.FieldValuesJson ) );
                if ( documents.TryGetValue( line.Id, out var document ) )
                {
                    signatures.Attach( registrant, document );
                }

                line.RegistrationId = registration.Id;
                map[line.Id] = registration.Id;
            }

            _rockContext.SaveChanges();
            return map;
        }

        /// <summary>
        /// Saves the gateway's transaction in a batch, with a detail per paying line on its
        /// instance's account. Returns the details by line item id; they are tied to their
        /// registrations once those exist.
        /// </summary>
        private Dictionary<int, FinancialTransactionDetail> SavePayment( FinancialTransaction transaction, Cart cart, Person payer, PricedCart priced, IReadOnlyDictionary<int, decimal> allocation,
            FinancialGateway financialGateway, IGatewayComponent gateway, ReferencePaymentInfo paymentInfo, string batchNamePrefix )
        {
            var instanceService = new RegistrationInstanceService( _rockContext );
            var details = new Dictionary<int, FinancialTransactionDetail>();

            transaction.AuthorizedPersonAliasId = payer.PrimaryAliasId;
            transaction.TransactionDateTime = RockDateTime.Now;
            transaction.FinancialGatewayId = financialGateway.Id;
            transaction.TransactionTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.TRANSACTION_TYPE_EVENT_REGISTRATION.AsGuid() ) ?? transaction.TransactionTypeValueId;
            transaction.SourceTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.FINANCIAL_SOURCE_TYPE_WEBSITE.AsGuid() );
            transaction.Summary = Summary( priced );
            if ( transaction.FinancialPaymentDetail == null )
            {
                transaction.FinancialPaymentDetail = new FinancialPaymentDetail();
            }

            // As Rock's RegistrationEntry: the gateway knows the payment details best, so this only
            // fills in what it left unset.
            if ( paymentInfo != null )
            {
                transaction.FinancialPaymentDetail.SetFromPaymentInfo( paymentInfo, gateway as GatewayComponent, _rockContext );
            }

            // Wait-listed campers pay nothing now; Rock bills them when they come off the list.
            foreach ( var line in cart.LineItems.Where( l => !l.IsWaitList ) )
            {
                // Each line posts what was paid toward it now: all it owes (net of its discount
                // code, so a code only reduces its own offering's account) or its share of a
                // deposit. The details add up to the charge; a line with nothing paid (a free
                // event may have no account) posts nothing.
                if ( !allocation.TryGetValue( line.Id, out var amount ) || amount <= 0m )
                {
                    continue;
                }

                var accountId = instanceService.Get( line.RegistrationInstanceId ).AccountId;
                var detail = new FinancialTransactionDetail { Amount = amount, AccountId = accountId.Value };
                transaction.TransactionDetails.Add( detail );
                details[line.Id] = detail;
            }

            var batchService = new FinancialBatchService( _rockContext );
            var batchChanges = new History.HistoryChangeList();
            var batch = batchService.GetForNewTransaction( transaction, batchNamePrefix.IsNullOrWhiteSpace() ? "Registration Cart" : batchNamePrefix );
            FinancialBatchService.EvaluateNewBatchHistory( batch, batchChanges );
            if ( batch.Id == 0 )
            {
                _rockContext.SaveChanges();
            }

            transaction.BatchId = batch.Id;
            new FinancialTransactionService( _rockContext ).Add( transaction );
            _rockContext.SaveChanges();

            batchService.IncrementControlAmount( batch.Id, transaction.TotalAmount, batchChanges );
            _rockContext.SaveChanges();

            HistoryService.SaveChanges( _rockContext, typeof( FinancialBatch ),
                Rock.SystemGuid.Category.HISTORY_FINANCIAL_BATCH.AsGuid(), batch.Id, batchChanges, true );
            return details;
        }
    }
}
