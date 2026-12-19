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
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using org.secc.RegistrationCart.Domain;
using org.secc.RegistrationCart.Domain.Pricing;
using org.secc.RegistrationCart.Model;
using Rock.Data;
using Rock.Model;

namespace org.secc.RegistrationCart.Services
{
    /// <summary>
    /// What each cart line owes and how little of it may be paid at checkout
    /// (<see cref="PaymentRules"/>), read from Rock the way Rock's own registration reads it: the
    /// template's Minimum Initial Payment and Default Payment, or the instance's when the
    /// template sets cost on the instance. Read live, not from a snapshot: they are payment
    /// terms, not prices, so a change staff make applies to carts not yet checked out.
    /// </summary>
    public class CartPayments
    {
        private readonly RockContext _rockContext;

        public CartPayments( RockContext rockContext )
        {
            _rockContext = rockContext;
        }

        /// <summary>One entry per priced line, in the priced cart's order.</summary>
        public List<LinePayment> Lines( Cart cart, PricedCart priced )
        {
            if ( cart == null || priced == null || !priced.Lines.Any() )
            {
                return new List<LinePayment>();
            }

            var instanceIds = cart.LineItems.Select( l => l.RegistrationInstanceId ).Distinct().ToList();
            var terms = new RegistrationInstanceService( _rockContext ).Queryable().AsNoTracking()
                .Where( i => instanceIds.Contains( i.Id ) )
                .Select( i => new
                {
                    i.Id,
                    SetCostOnInstance = i.RegistrationTemplate.SetCostOnInstance,
                    InstanceMinimum = i.MinimumInitialPayment,
                    InstanceDefault = i.DefaultPayment,
                    TemplateMinimum = i.RegistrationTemplate.MinimumInitialPayment,
                    TemplateDefault = i.RegistrationTemplate.DefaultPayment
                } )
                .ToList()
                .ToDictionary( i => i.Id );
            var eventStarts = new CatalogService( _rockContext ).GetEventStarts( instanceIds );
            var instanceByLine = cart.LineItems.ToDictionary( l => l.Id, l => l.RegistrationInstanceId );

            var lines = new List<LinePayment>();
            foreach ( var line in priced.Lines )
            {
                var amountDue = line.LineTotal - priced.DiscountFor( line.LineItemId );
                decimal? minimum = null;
                decimal? defaultPayment = null;
                System.DateTime? eventStart = null;
                if ( instanceByLine.TryGetValue( line.LineItemId, out var instanceId ) )
                {
                    if ( terms.TryGetValue( instanceId, out var term ) )
                    {
                        var onInstance = term.SetCostOnInstance == true;
                        minimum = onInstance ? term.InstanceMinimum : term.TemplateMinimum;
                        defaultPayment = onInstance ? term.InstanceDefault : term.TemplateDefault;
                    }

                    eventStarts.TryGetValue( instanceId, out eventStart );
                }

                lines.Add( new LinePayment( line.LineItemId, amountDue, minimum, defaultPayment, eventStart ) );
            }

            return lines;
        }
    }
}
