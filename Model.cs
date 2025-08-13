using System; 
namespace OracleSchemaExport
{
    public class SqlObjectModel
    {
        public string Name { get; set; }
        public string Schema { get; set; }
        public string Type { get; set; }
        public string CreateDate { get; set; }
        public string LastModifyDate { get; set; }
    }
}
