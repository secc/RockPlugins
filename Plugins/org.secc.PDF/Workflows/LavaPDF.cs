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
using System.ComponentModel;
using System.ComponentModel.Composition;
using Rock;
using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Workflow;

namespace org.secc.PDF
{
    [ActionCategory( "PDF" )]
    [Description( "Creates pdf from lava" )]
    [Export( typeof( Rock.Workflow.ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Lava PDF" )]

    //Settings
    [CodeEditorField( "Lava", Description = "The lava to convert to a PDF", EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava, EditorHeight = 300, Order = 1 )]
    [CodeEditorField( "Header", Description = "The html/lava to use in the page header.", EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava, EditorHeight = 100, IsRequired = false, Order = 2 )]
    [CodeEditorField( "Footer", Description = "The html/lava to use in the page footer.", EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava, EditorHeight = 100, IsRequired = false, Order = 3 )]
    [WorkflowAttribute( "PDF", "Binary File attribute to output PDF to.", fieldTypeClassNames: new string[] { "Rock.Field.Types.FileFieldType" }, order: 4 )]
    [TextField( "Document Name", "The name of the document <span class='tip tip-lava'></span>.", true, "LavaDocument.pdf", order: 5 )]
    public class LavaPDF : ActionComponent
    {
        /// <summary>
        /// Executes the action.
        /// </summary>
        public override bool Execute( RockContext rockContext, WorkflowAction action, object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            try
            {
                string html = GetActionAttributeValue( action, "Lava" ).ResolveMergeFields( GetMergeFields( action ) );
                string header = GetActionAttributeValue( action, "Header" ).ResolveMergeFields( GetMergeFields( action ) );
                string footer = GetActionAttributeValue( action, "Footer" ).ResolveMergeFields( GetMergeFields( action ) );
                string documentName = GetActionAttributeValue( action, "DocumentName" ).ResolveMergeFields( GetMergeFields( action ) );

                BinaryFile pdfBinary = GeneratePdf( html, header, footer, rockContext, documentName );

                Guid guid = GetAttributeValue( action, "PDF" ).AsGuid();
                if ( !guid.IsEmpty() )
                {
                    SaveAndAssignPdf( pdfBinary, guid, action, rockContext );
                }

                return true;
            }
            catch ( Exception ex )
            {
                errorMessages.Add( ex.Message );
                return false;
            }
        }

        /// <summary>
        /// Extracted for testability: Wraps the static Utility call
        /// </summary>
        protected virtual BinaryFile GeneratePdf( string html, string header, string footer, RockContext rockContext, string documentName )
        {
            return Utility.HtmlToPdf( html, header, footer, rockContext, documentName );
        }

        /// <summary>
        /// Extracted for testability: Wraps the database context updates and cache calls
        /// </summary>
        protected virtual void SaveAndAssignPdf( BinaryFile pdfBinary, Guid destinationAttributeGuid, WorkflowAction action, RockContext rockContext )
        {
            var destinationAttribute = AttributeCache.Get( destinationAttributeGuid, rockContext );
            if ( destinationAttribute != null )
            {
                // Update the file type if necessary
                Guid binaryFileTypeGuid = Guid.Empty;
                var binaryFileTypeQualifier = destinationAttribute.QualifierValues["binaryFileType"];
                if ( !String.IsNullOrWhiteSpace( binaryFileTypeQualifier.Value ) )
                {
                    binaryFileTypeGuid = binaryFileTypeQualifier.Value.AsGuid();
                    pdfBinary.BinaryFileTypeId = new BinaryFileTypeService( rockContext ).Get( binaryFileTypeGuid ).Id;
                }

                BinaryFileService binaryFileService = new BinaryFileService( rockContext );
                binaryFileService.Add( pdfBinary );
                rockContext.SaveChanges();

                // Now store the attribute
                if ( destinationAttribute.EntityTypeId == new Workflow().TypeId )
                {
                    action.Activity.Workflow.SetAttributeValue( destinationAttribute.Key, pdfBinary.Guid.ToString() );
                }
                else if ( destinationAttribute.EntityTypeId == new WorkflowActivity().TypeId )
                {
                    action.Activity.SetAttributeValue( destinationAttribute.Key, pdfBinary.Guid.ToString() );
                }
            }
        }
    }
}